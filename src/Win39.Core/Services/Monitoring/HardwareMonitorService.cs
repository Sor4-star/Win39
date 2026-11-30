using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Monitoring;

public sealed class HardwareMonitorService : IDisposable
{
    private const string LogSource = "HardwareMonitor";
    private const string PawnIoPackageId = "namazso.PawnIO";
    private const string NativeModeLabel = "Native User-Mode";
    private const string NativeFallbackLabel = "Native User-Mode (Kernel Blocked)";
    private const string KernelModeLabel = "PawnIO Kernel Sensors";

    private readonly IPawnIoDetector _pawnIoDetector;
    private readonly INativeMetricsProvider _nativeProvider;
    private readonly IKernelSensorProvider _kernelProvider;
    private readonly WingetService _winget;
    private readonly ILogService _log;

    private bool _kernelFallbackActive;
    private bool _disposed;

    public HardwareMonitorService(
        IPawnIoDetector pawnIoDetector,
        INativeMetricsProvider nativeProvider,
        IKernelSensorProvider kernelProvider,
        WingetService winget,
        ILogService log)
    {
        ArgumentNullException.ThrowIfNull(pawnIoDetector);
        ArgumentNullException.ThrowIfNull(nativeProvider);
        ArgumentNullException.ThrowIfNull(kernelProvider);
        ArgumentNullException.ThrowIfNull(winget);
        ArgumentNullException.ThrowIfNull(log);

        _pawnIoDetector = pawnIoDetector;
        _nativeProvider = nativeProvider;
        _kernelProvider = kernelProvider;
        _winget = winget;
        _log = log;
    }

    public bool IsPawnIoInstalled => _pawnIoDetector.IsInstalled();

    public Task<HardwareInventory> GetInventoryAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _nativeProvider.GetInventoryAsync(ct);
    }

    public async Task<HardwareSnapshot> SampleAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var nativeRaw = await _nativeProvider.SampleAsync(ct).ConfigureAwait(false);
        var native = SanitizeSnapshot(nativeRaw, isPawnIoActive: false, modeLabel: NativeModeLabel);

        if (!IsPawnIoInstalled)
        {
            // Never touch LibreHardwareMonitorLib when PawnIO is absent (zero Defender false positives).
            return native;
        }

        if (_kernelFallbackActive)
        {
            return native with { ModeLabel = NativeFallbackLabel };
        }

        try
        {
            if (!_kernelProvider.IsOpen && !_kernelProvider.TryOpen())
            {
                _kernelFallbackActive = true;
                _log.Warn(LogSource, "PawnIO detected, but kernel sensor provider failed to open. Falling back to native user-mode.");
                return native with { ModeLabel = NativeFallbackLabel };
            }

            var reading = _kernelProvider.ReadSensors();
            if (reading is null)
            {
                return native;
            }

            return MergeKernelReading(native, reading);
        }
        catch (Exception ex)
        {
            _kernelFallbackActive = true;
            _log.Warn(LogSource, $"Kernel sensor access failed ({ex.GetType().Name}: {ex.Message}). Falling back to native user-mode.");
            SafeCloseKernelProvider();
            return native with { ModeLabel = NativeFallbackLabel };
        }
    }

    public async Task<bool> InstallPawnIoAsync(Action<string>? onLog = null, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _log.Info(LogSource, $"Installing signed PawnIO driver via winget ({PawnIoPackageId})...");
        onLog?.Invoke($"Installing {PawnIoPackageId} via winget...");

        var result = await _winget.InstallBatchAsync([PawnIoPackageId], onLog: onLog, ct: ct).ConfigureAwait(false);
        if (result.Succeeded > 0)
        {
            _kernelFallbackActive = false;
            _log.Info(LogSource, "PawnIO installation completed. Kernel sensors will activate on next sample.");
            onLog?.Invoke("PawnIO installed successfully.");
            return true;
        }

        var error = result.Messages.FirstOrDefault() ?? "Unknown winget error";
        _log.Warn(LogSource, $"PawnIO installation failed: {error}");
        onLog?.Invoke($"PawnIO installation failed: {error}");
        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SafeCloseKernelProvider();

        try
        {
            _kernelProvider.Dispose();
        }
        catch
        {
            // Ignore disposal exceptions.
        }

        try
        {
            _nativeProvider.Dispose();
        }
        catch
        {
            // Ignore disposal exceptions.
        }
    }

    private void SafeCloseKernelProvider()
    {
        try
        {
            _kernelProvider.Close();
        }
        catch
        {
            // Ignore close errors during fallback/disposal.
        }
    }

    private static HardwareSnapshot MergeKernelReading(HardwareSnapshot native, KernelSensorReading reading)
    {
        var mergedDisks = native.Disks;
        if (reading.DiskTempsC is { Count: > 0 } && native.Disks.Count > 0)
        {
            var tempList = reading.DiskTempsC.Values.Where(double.IsFinite).ToArray();
            if (tempList.Length > 0)
            {
                var updated = new List<DiskMetric>(native.Disks.Count);
                for (var i = 0; i < native.Disks.Count; i++)
                {
                    var disk = native.Disks[i];
                    var temp = i < tempList.Length ? tempList[i] : disk.TempC;
                    updated.Add(disk with { TempC = SanitizeNullable(temp) });
                }

                mergedDisks = updated;
            }
        }

        var merged = native with
        {
            CpuTempC = SanitizeNullable(reading.CpuTempC) ?? native.CpuTempC,
            CpuClockMhz = SanitizeNullable(reading.CpuClockMhz) ?? native.CpuClockMhz,
            GpuName = !string.IsNullOrWhiteSpace(reading.GpuName) ? reading.GpuName.Trim() : native.GpuName,
            GpuUsagePercent = SanitizeNullable(reading.GpuUsagePercent) ?? native.GpuUsagePercent,
            GpuTempC = SanitizeNullable(reading.GpuTempC) ?? native.GpuTempC,
            GpuVramUsedMb = SanitizeNullable(reading.GpuVramUsedMb) ?? native.GpuVramUsedMb,
            GpuVramTotalMb = SanitizeNullable(reading.GpuVramTotalMb) ?? native.GpuVramTotalMb,
            Disks = mergedDisks,
            IsPawnIoActive = true,
            ModeLabel = KernelModeLabel
        };

        return SanitizeSnapshot(merged, isPawnIoActive: true, modeLabel: KernelModeLabel);
    }

    private static HardwareSnapshot SanitizeSnapshot(HardwareSnapshot snapshot, bool isPawnIoActive, string modeLabel)
    {
        var disks = (snapshot.Disks ?? [])
            .Select(d => new DiskMetric(
                Name: string.IsNullOrWhiteSpace(d.Name) ? "Unknown" : d.Name,
                FreeGb: SanitizeNonNegative(d.FreeGb),
                TotalGb: SanitizeNonNegative(d.TotalGb),
                ReadMbps: SanitizeNonNegative(d.ReadMbps),
                WriteMbps: SanitizeNonNegative(d.WriteMbps),
                TempC: SanitizeNullable(d.TempC)))
            .ToArray();

        var processes = (snapshot.TopProcesses ?? [])
            .Select(p => new ProcessMetric(
                Pid: p.Pid,
                Name: string.IsNullOrWhiteSpace(p.Name) ? "Unknown" : p.Name,
                MemoryMb: SanitizeNonNegative(p.MemoryMb),
                CpuPercent: SanitizePercent(p.CpuPercent)))
            .ToArray();

        return new HardwareSnapshot(
            CpuUsagePercent: SanitizePercent(snapshot.CpuUsagePercent),
            CpuTempC: SanitizeNullable(snapshot.CpuTempC),
            CpuClockMhz: SanitizeNullable(snapshot.CpuClockMhz),
            GpuName: string.IsNullOrWhiteSpace(snapshot.GpuName) ? "Unknown GPU" : snapshot.GpuName,
            GpuUsagePercent: SanitizeNullablePercent(snapshot.GpuUsagePercent),
            GpuTempC: SanitizeNullable(snapshot.GpuTempC),
            GpuVramUsedMb: SanitizeNullableNonNegative(snapshot.GpuVramUsedMb),
            GpuVramTotalMb: SanitizeNullableNonNegative(snapshot.GpuVramTotalMb),
            RamUsedGb: SanitizeNonNegative(snapshot.RamUsedGb),
            RamTotalGb: SanitizeNonNegative(snapshot.RamTotalGb),
            Disks: disks,
            NetworkDownMbps: SanitizeNonNegative(snapshot.NetworkDownMbps),
            NetworkUpMbps: SanitizeNonNegative(snapshot.NetworkUpMbps),
            TopProcesses: processes,
            IsPawnIoActive: isPawnIoActive,
            ModeLabel: modeLabel);
    }

    private static double SanitizePercent(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, 0.0, 100.0) : 0.0;

    private static double? SanitizeNullablePercent(double? value) =>
        value.HasValue && double.IsFinite(value.Value) ? Math.Clamp(value.Value, 0.0, 100.0) : null;

    private static double SanitizeNonNegative(double value) =>
        double.IsFinite(value) && value >= 0.0 ? value : 0.0;

    private static double? SanitizeNullableNonNegative(double? value) =>
        value.HasValue && double.IsFinite(value.Value) && value.Value >= 0.0 ? value.Value : null;

    private static double? SanitizeNullable(double? value) =>
        value.HasValue && double.IsFinite(value.Value) ? value.Value : null;
}
