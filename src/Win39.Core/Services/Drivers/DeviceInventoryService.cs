using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Drivers;

public sealed class DeviceInventoryService
{
    private const string LogSource = "DeviceInventoryService";

    private readonly ILogService _log;

    public DeviceInventoryService(ILogService log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public Task<IReadOnlyList<DriverDevice>> ScanDevicesAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<DriverDevice>>(() =>
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var signedDrivers = QuerySignedDrivers(ct);
                var devices = QueryPnpEntities(signedDrivers, ct);
                var sorted = SortDevices(devices);

                _log.Info(LogSource, $"Scanned {sorted.Count} PnP devices ({sorted.Count(d => d.HasError)} with errors).");
                return sorted;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Error(LogSource, "Failed to scan PnP devices via WMI.", ex);
                return [];
            }
        }, ct);
    }

    internal static IReadOnlyList<DriverDevice> SortDevices(IEnumerable<DriverDevice> devices) =>
        devices
            .OrderByDescending(d => d.HasError)
            .ThenBy(d => d.DeviceClass, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private Dictionary<string, (string? Version, string? Date)> QuerySignedDrivers(CancellationToken ct)
    {
        var map = new Dictionary<string, (string? Version, string? Date)>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, DriverVersion, DriverDate FROM Win32_PnPSignedDriver");
            using var collection = searcher.Get();

            foreach (ManagementBaseObject item in collection)
            {
                using (item)
                {
                    ct.ThrowIfCancellationRequested();

                    var deviceId = ReadString(item, "DeviceID");
                    if (string.IsNullOrWhiteSpace(deviceId))
                    {
                        continue;
                    }

                    var version = ReadString(item, "DriverVersion");
                    var date = FormatDmtfDate(ReadString(item, "DriverDate"));

                    map[deviceId] = (version, date);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn(LogSource, $"Unable to query Win32_PnPSignedDriver metadata: {ex.Message}");
        }

        return map;
    }

    private static List<DriverDevice> QueryPnpEntities(
        Dictionary<string, (string? Version, string? Date)> signedDrivers,
        CancellationToken ct)
    {
        var devices = new List<DriverDevice>();

        using var searcher = new ManagementObjectSearcher(
            "SELECT DeviceID, Name, PNPClass, Manufacturer, ConfigManagerErrorCode FROM Win32_PnPEntity");
        using var collection = searcher.Get();

        foreach (ManagementBaseObject item in collection)
        {
            using (item)
            {
                ct.ThrowIfCancellationRequested();

                var deviceId = ReadString(item, "DeviceID");
                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    continue;
                }

                var name = ReadString(item, "Name") ?? deviceId;
                var deviceClass = ReadString(item, "PNPClass") ?? "Unknown";
                var manufacturer = ReadString(item, "Manufacturer") ?? "Unknown";
                var errorCode = ReadInt(item, "ConfigManagerErrorCode");

                signedDrivers.TryGetValue(deviceId, out var driverMeta);

                devices.Add(new DriverDevice(
                    DeviceId: deviceId,
                    Name: name,
                    DeviceClass: deviceClass,
                    Manufacturer: manufacturer,
                    DriverVersion: driverMeta.Version,
                    DriverDate: driverMeta.Date,
                    ConfigManagerErrorCode: errorCode,
                    HasError: errorCode != 0));
            }
        }

        return devices;
    }

    private static string? ReadString(ManagementBaseObject obj, string propertyName)
    {
        try
        {
            var value = obj[propertyName]?.ToString()?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        catch
        {
            return null;
        }
    }

    private static int ReadInt(ManagementBaseObject obj, string propertyName)
    {
        try
        {
            var raw = obj[propertyName];
            return raw is null ? 0 : Convert.ToInt32(raw, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    private static string? FormatDmtfDate(string? dmtfDate)
    {
        if (string.IsNullOrWhiteSpace(dmtfDate))
        {
            return null;
        }

        try
        {
            var dt = ManagementDateTimeConverter.ToDateTime(dmtfDate);
            return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch
        {
            return dmtfDate;
        }
    }
}
