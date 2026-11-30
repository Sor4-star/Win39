using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Drivers;

public sealed class WindowsUpdateDriverService
{
    private const string LogSource = "WindowsUpdateDriverService";
    private const string SessionProgId = "Microsoft.Update.Session";
    private const string UpdateCollectionProgId = "Microsoft.Update.UpdateColl";
    private const string DriverSearchQuery = "IsInstalled=0 and Type='Driver'";

    private readonly ILogService _log;

    public WindowsUpdateDriverService(ILogService log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public Task<IReadOnlyList<DriverUpdateItem>> SearchDriverUpdatesAsync(CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<DriverUpdateItem>>(() =>
        {
            ct.ThrowIfCancellationRequested();

            object? session = null;
            object? searcher = null;
            object? searchResult = null;
            object? updates = null;

            try
            {
                var sessionType = Type.GetTypeFromProgID(SessionProgId);
                if (sessionType is null)
                {
                    _log.Warn(LogSource, $"COM ProgID '{SessionProgId}' is not registered on this system.");
                    return [];
                }

                session = Activator.CreateInstance(sessionType);
                if (session is null)
                {
                    _log.Warn(LogSource, $"Failed to instantiate '{SessionProgId}'.");
                    return [];
                }

                searcher = InvokeMethod(session, "CreateUpdateSearcher");
                if (searcher is null)
                {
                    return [];
                }

                ct.ThrowIfCancellationRequested();
                _log.Info(LogSource, $"Searching Windows Update for drivers ({DriverSearchQuery})...");
                searchResult = InvokeMethod(searcher, "Search", DriverSearchQuery);
                if (searchResult is null)
                {
                    return [];
                }

                updates = GetProperty(searchResult, "Updates");
                if (updates is null)
                {
                    return [];
                }

                var count = ConvertToInt32(GetProperty(updates, "Count"));
                var items = new List<DriverUpdateItem>(count);

                for (var i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();

                    object? update = null;
                    object? identity = null;

                    try
                    {
                        update = GetIndexedProperty(updates, "Item", i);
                        if (update is null)
                        {
                            continue;
                        }

                        identity = GetProperty(update, "Identity");
                        var updateId = identity is null
                            ? string.Empty
                            : GetProperty(identity, "UpdateID")?.ToString()?.Trim() ?? string.Empty;

                        if (string.IsNullOrEmpty(updateId))
                        {
                            continue;
                        }

                        var title = TryGetProperty(update, "Title")?.ToString()?.Trim() ?? updateId;
                        var manufacturer = NullIfWhiteSpace(TryGetProperty(update, "DriverManufacturer")?.ToString());
                        var model = NullIfWhiteSpace(TryGetProperty(update, "DriverModel")?.ToString());
                        var maxDownloadSize = ConvertToInt64(TryGetProperty(update, "MaxDownloadSize"));
                        var rebootRequired = ConvertToBoolean(TryGetProperty(update, "RebootRequired"));

                        items.Add(new DriverUpdateItem(
                            UpdateId: updateId,
                            Title: title,
                            DriverManufacturer: manufacturer,
                            DriverModel: model,
                            MaxDownloadSizeBytes: maxDownloadSize,
                            RebootRequired: rebootRequired));
                    }
                    finally
                    {
                        ReleaseComObjectSafe(identity);
                        ReleaseComObjectSafe(update);
                    }
                }

                _log.Info(LogSource, $"Found {items.Count} driver update(s) via Windows Update.");
                return items;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _log.Error(LogSource, "Failed to search Windows Update for driver updates.", ex);
                return [];
            }
            finally
            {
                ReleaseComObjectSafe(updates);
                ReleaseComObjectSafe(searchResult);
                ReleaseComObjectSafe(searcher);
                ReleaseComObjectSafe(session);
            }
        }, ct);
    }

    public Task<DriverInstallResult> InstallUpdatesAsync(
        IEnumerable<string> updateIds,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(updateIds);

        var requestedIds = new HashSet<string>(
            updateIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.OrdinalIgnoreCase);

        if (requestedIds.Count == 0)
        {
            return Task.FromResult(new DriverInstallResult(
                Success: true,
                InstalledCount: 0,
                RebootRequired: false,
                Messages: ["No driver updates selected."]));
        }

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            var messages = new List<string>();
            object? session = null;
            object? searcher = null;
            object? searchResult = null;
            object? updates = null;
            object? toInstall = null;
            object? downloader = null;
            object? downloadResult = null;
            object? installer = null;
            object? installResult = null;
            var retainedUpdates = new List<object>();

            try
            {
                var sessionType = Type.GetTypeFromProgID(SessionProgId);
                var collectionType = Type.GetTypeFromProgID(UpdateCollectionProgId);
                if (sessionType is null || collectionType is null)
                {
                    var msg = "Windows Update Agent COM components are not available on this system.";
                    _log.Warn(LogSource, msg);
                    onLog?.Invoke(msg);
                    return new DriverInstallResult(false, 0, false, [msg]);
                }

                session = Activator.CreateInstance(sessionType);
                toInstall = Activator.CreateInstance(collectionType);
                if (session is null || toInstall is null)
                {
                    var msg = "Failed to initialize Windows Update COM session.";
                    _log.Error(LogSource, msg);
                    onLog?.Invoke(msg);
                    return new DriverInstallResult(false, 0, false, [msg]);
                }

                searcher = InvokeMethod(session, "CreateUpdateSearcher");
                if (searcher is null)
                {
                    return new DriverInstallResult(false, 0, false, ["Failed to create Windows Update searcher."]);
                }

                onLog?.Invoke("Querying Windows Update for selected driver updates...");
                searchResult = InvokeMethod(searcher, "Search", DriverSearchQuery);
                updates = searchResult is null ? null : GetProperty(searchResult, "Updates");

                var count = updates is null ? 0 : ConvertToInt32(GetProperty(updates, "Count"));
                for (var i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();

                    object? update = null;
                    object? identity = null;
                    var keepUpdate = false;

                    try
                    {
                        update = GetIndexedProperty(updates!, "Item", i);
                        if (update is null)
                        {
                            continue;
                        }

                        identity = GetProperty(update, "Identity");
                        var updateId = identity is null
                            ? string.Empty
                            : GetProperty(identity, "UpdateID")?.ToString()?.Trim() ?? string.Empty;

                        if (!requestedIds.Contains(updateId))
                        {
                            continue;
                        }

                        if (!ConvertToBoolean(GetProperty(update, "EulaAccepted")))
                        {
                            InvokeMethod(update, "AcceptEula");
                        }

                        InvokeMethod(toInstall, "Add", update);
                        retainedUpdates.Add(update);
                        keepUpdate = true;

                        var title = GetProperty(update, "Title")?.ToString()?.Trim() ?? updateId;
                        var queuedMsg = $"Queued driver update: {title}";
                        messages.Add(queuedMsg);
                        onLog?.Invoke(queuedMsg);
                    }
                    finally
                    {
                        ReleaseComObjectSafe(identity);
                        if (!keepUpdate)
                        {
                            ReleaseComObjectSafe(update);
                        }
                    }
                }

                var selectedCount = ConvertToInt32(GetProperty(toInstall, "Count"));
                if (selectedCount == 0)
                {
                    var noneMsg = "No matching pending driver updates were found.";
                    _log.Warn(LogSource, noneMsg);
                    onLog?.Invoke(noneMsg);
                    messages.Add(noneMsg);
                    return new DriverInstallResult(false, 0, false, messages);
                }

                ct.ThrowIfCancellationRequested();
                onLog?.Invoke($"Downloading {selectedCount} driver update(s)...");
                _log.Info(LogSource, $"Downloading {selectedCount} driver update(s)...");

                downloader = InvokeMethod(session, "CreateUpdateDownloader");
                if (downloader is null)
                {
                    return new DriverInstallResult(false, 0, false, ["Failed to create Windows Update downloader."]);
                }

                SetProperty(downloader, "Updates", toInstall);
                downloadResult = InvokeMethod(downloader, "Download");
                var downloadCode = downloadResult is null ? 0 : ConvertToInt32(GetProperty(downloadResult, "ResultCode"));
                if (downloadCode is not (2 or 3))
                {
                    var dlFailMsg = $"Driver update download failed (WUA ResultCode={downloadCode}).";
                    _log.Warn(LogSource, dlFailMsg);
                    onLog?.Invoke(dlFailMsg);
                    messages.Add(dlFailMsg);
                    return new DriverInstallResult(false, 0, false, messages);
                }

                ct.ThrowIfCancellationRequested();
                onLog?.Invoke($"Installing {selectedCount} driver update(s)...");
                _log.Info(LogSource, $"Installing {selectedCount} driver update(s)...");

                installer = InvokeMethod(session, "CreateUpdateInstaller");
                if (installer is null)
                {
                    return new DriverInstallResult(false, 0, false, ["Failed to create Windows Update installer."]);
                }

                SetProperty(installer, "Updates", toInstall);
                installResult = InvokeMethod(installer, "Install");

                var installCode = installResult is null ? 0 : ConvertToInt32(TryGetProperty(installResult, "ResultCode"));
                var rebootRequired = installResult is not null && ConvertToBoolean(TryGetProperty(installResult, "RebootRequired"));
                var installedCount = CountInstalledUpdates(installResult, installCode, selectedCount);
                var succeeded = installCode == 2 || (installCode == 3 && installedCount > 0);

                var summary = succeeded
                    ? $"Installed {installedCount} driver update(s). Reboot required: {rebootRequired}."
                    : $"Driver update installation failed (WUA ResultCode={installCode}).";

                messages.Add(summary);
                onLog?.Invoke(summary);
                if (succeeded)
                {
                    _log.Info(LogSource, summary);
                }
                else
                {
                    _log.Warn(LogSource, summary);
                }

                return new DriverInstallResult(succeeded, installedCount, rebootRequired, messages);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var errMsg = $"Driver update installation error: {ex.Message}";
                _log.Error(LogSource, errMsg, ex);
                onLog?.Invoke(errMsg);
                messages.Add(errMsg);
                return new DriverInstallResult(false, 0, false, messages);
            }
            finally
            {
                ReleaseComObjectSafe(installResult);
                ReleaseComObjectSafe(installer);
                ReleaseComObjectSafe(downloadResult);
                ReleaseComObjectSafe(downloader);
                foreach (var retained in retainedUpdates)
                {
                    ReleaseComObjectSafe(retained);
                }

                ReleaseComObjectSafe(toInstall);
                ReleaseComObjectSafe(updates);
                ReleaseComObjectSafe(searchResult);
                ReleaseComObjectSafe(searcher);
                ReleaseComObjectSafe(session);
            }
        }, ct);
    }

    private static int CountInstalledUpdates(object? installResult, int installCode, int selectedCount)
    {
        if (installResult is null || selectedCount <= 0)
        {
            return 0;
        }

        if (installCode == 2)
        {
            return selectedCount;
        }

        if (installCode != 3)
        {
            return 0;
        }

        var installedCount = 0;
        var queriedAny = false;

        for (var i = 0; i < selectedCount; i++)
        {
            object? itemResult = null;
            try
            {
                itemResult = InvokeMethod(installResult, "GetUpdateResult", i);
                if (itemResult is null)
                {
                    continue;
                }

                queriedAny = true;
                var itemCode = ConvertToInt32(TryGetProperty(itemResult, "ResultCode"));
                if (itemCode == 2)
                {
                    installedCount++;
                }
            }
            catch
            {
                // Ignore per-item query errors and continue inspecting remaining updates.
            }
            finally
            {
                ReleaseComObjectSafe(itemResult);
            }
        }

        return queriedAny ? installedCount : selectedCount;
    }

    private static object? InvokeMethod(object target, string methodName, params object[] args) =>
        target.GetType().InvokeMember(
            methodName,
            BindingFlags.InvokeMethod,
            binder: null,
            target: target,
            args: args,
            culture: CultureInfo.InvariantCulture);

    private static object? GetProperty(object target, string propertyName) =>
        target.GetType().InvokeMember(
            propertyName,
            BindingFlags.GetProperty,
            binder: null,
            target: target,
            args: null,
            culture: CultureInfo.InvariantCulture);

    private static object? TryGetProperty(object target, string propertyName)
    {
        try
        {
            return GetProperty(target, propertyName);
        }
        catch
        {
            return null;
        }
    }

    private static object? GetIndexedProperty(object target, string propertyName, int index) =>
        target.GetType().InvokeMember(
            propertyName,
            BindingFlags.GetProperty,
            binder: null,
            target: target,
            args: [index],
            culture: CultureInfo.InvariantCulture);

    private static void SetProperty(object target, string propertyName, object value) =>
        target.GetType().InvokeMember(
            propertyName,
            BindingFlags.SetProperty,
            binder: null,
            target: target,
            args: [value],
            culture: CultureInfo.InvariantCulture);

    private static int ConvertToInt32(object? value) =>
        value is null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);

    private static long ConvertToInt64(object? value) =>
        value is null ? 0L : Convert.ToInt64(value, CultureInfo.InvariantCulture);

    private static bool ConvertToBoolean(object? value) =>
        value is not null && Convert.ToBoolean(value, CultureInfo.InvariantCulture);

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void ReleaseComObjectSafe(object? comObject)
    {
        if (comObject is null)
        {
            return;
        }

        try
        {
            if (Marshal.IsComObject(comObject))
            {
                Marshal.FinalReleaseComObject(comObject);
            }
        }
        catch
        {
            // Ignore errors during COM cleanup.
        }
    }
}
