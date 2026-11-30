using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Apps;

public sealed partial class WingetService
{
    private const string LogSource = "WingetService";

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._+-]{1,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidPackageIdRegex();

    private static readonly string[] NonInteractiveFlags =
    [
        "--accept-package-agreements",
        "--accept-source-agreements",
        "--disable-interactivity"
    ];

    private static readonly string[] SourceOnlyFlags =
    [
        "--accept-source-agreements",
        "--disable-interactivity"
    ];

    public static bool IsValidPackageId(string? packageId) =>
        !string.IsNullOrWhiteSpace(packageId) && ValidPackageIdRegex().IsMatch(packageId.Trim());

    private readonly ICommandRunner _runner;
    private readonly ILogService _log;
    private readonly WingetOutputParser _parser;

    public WingetService(ICommandRunner runner, ILogService log)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(log);

        _runner = runner;
        _log = log;
        _parser = new WingetOutputParser();
    }

    public async Task<WingetStatus> CheckStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _runner.RunAsync("winget", "--version", ct: ct).ConfigureAwait(false);
            var version = ExtractFirstNonEmptyLine(result.StandardOutput);

            if (result.ExitCode == 0 && !string.IsNullOrWhiteSpace(version))
            {
                _log.Info(LogSource, $"Winget detected: {version}");
                return new WingetStatus(true, version, $"Winget {version} is available.");
            }

            var err = ExtractFirstNonEmptyLine(result.StandardError)
                ?? $"Winget exited with code {result.ExitCode}.";
            _log.Warn(LogSource, $"Winget unavailable: {err}");
            return new WingetStatus(false, null, err);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, "Failed to invoke winget.exe.", ex);
            return new WingetStatus(false, null, $"Winget is not available: {ex.Message}");
        }
    }

    public async Task<bool> RepairOrBootstrapAsync(Action<string>? onLog = null, CancellationToken ct = default)
    {
        string[] psArgs =
        [
            "-NoProfile",
            "-Command",
            "Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe"
        ];

        _log.Info(LogSource, "Attempting to repair or register Microsoft.DesktopAppInstaller (winget)...");
        onLog?.Invoke("Repairing / registering Windows App Installer (winget)...");

        try
        {
            var result = await _runner.RunAsync("powershell.exe", psArgs, onLog, ct).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                _log.Info(LogSource, "Winget repair/bootstrap command completed successfully.");
                onLog?.Invoke("Winget repair completed successfully.");
                return true;
            }

            _log.Warn(LogSource, $"Winget repair failed with exit code {result.ExitCode}: {result.StandardError}");
            onLog?.Invoke($"Winget repair failed (exit code {result.ExitCode}).");
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, "Exception while repairing winget.", ex);
            onLog?.Invoke($"Winget repair error: {ex.Message}");
            return false;
        }
    }

    public async Task<IReadOnlyList<WingetPackageRow>> SearchAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var args = new List<string> { "search", "--query", query.Trim() };
        args.AddRange(SourceOnlyFlags);

        try
        {
            var result = await _runner.RunAsync("winget", args, ct: ct).ConfigureAwait(false);
            return _parser.ParseTable(result.StandardOutput);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, $"Winget search failed for query '{query}'.", ex);
            return [];
        }
    }

    public async Task<IReadOnlyList<WingetPackageRow>> GetUpgradesAsync(CancellationToken ct = default)
    {
        var args = new List<string> { "upgrade" };
        args.AddRange(SourceOnlyFlags);

        try
        {
            var result = await _runner.RunAsync("winget", args, ct: ct).ConfigureAwait(false);
            return _parser.ParseTable(result.StandardOutput);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, "Failed to query winget upgrades.", ex);
            return [];
        }
    }

    public Task<BatchOperationResult> InstallBatchAsync(
        IEnumerable<string> packageIds,
        IProgress<BatchProgress>? progress = null,
        Action<string>? onLog = null,
        CancellationToken ct = default) =>
        RunBatchAsync(
            packageIds,
            verb: "install",
            inProgressLabel: "Installing",
            completedLabel: "Installed",
            progress,
            onLog,
            ct);

    public Task<BatchOperationResult> UpgradeBatchAsync(
        IEnumerable<string> packageIds,
        IProgress<BatchProgress>? progress = null,
        Action<string>? onLog = null,
        CancellationToken ct = default) =>
        RunBatchAsync(
            packageIds,
            verb: "upgrade",
            inProgressLabel: "Upgrading",
            completedLabel: "Upgraded",
            progress,
            onLog,
            ct);

    public async Task<bool> UninstallAsync(string packageId, Action<string>? onLog = null, CancellationToken ct = default)
    {
        if (!IsValidPackageId(packageId))
        {
            _log.Warn(LogSource, $"Rejected invalid Winget package ID '{packageId}'.");
            onLog?.Invoke($"Invalid Winget package ID '{packageId}'.");
            return false;
        }

        var safeId = packageId.Trim();
        var args = new List<string> { "uninstall", "--id", safeId, "-e", "--silent" };
        args.AddRange(SourceOnlyFlags);

        _log.Info(LogSource, $"Uninstalling package '{safeId}'...");
        onLog?.Invoke($"Uninstalling {safeId}...");

        try
        {
            var result = await _runner.RunAsync("winget", args, onLog, ct).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                _log.Info(LogSource, $"Uninstalled '{safeId}' successfully.");
                return true;
            }

            _log.Warn(LogSource, $"Failed to uninstall '{safeId}' (exit code {result.ExitCode}).");
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, $"Exception uninstalling '{safeId}'.", ex);
            onLog?.Invoke($"Error uninstalling {safeId}: {ex.Message}");
            return false;
        }
    }

    private async Task<BatchOperationResult> RunBatchAsync(
        IEnumerable<string> packageIds,
        string verb,
        string inProgressLabel,
        string completedLabel,
        IProgress<BatchProgress>? progress,
        Action<string>? onLog,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(packageIds);

        var targets = packageIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (targets.Length == 0)
        {
            return new BatchOperationResult(0, 0, [], []);
        }

        var succeeded = 0;
        var failed = 0;
        var failedItems = new List<string>();
        var messages = new List<string>();
        var completed = 0;

        foreach (var id in targets)
        {
            ct.ThrowIfCancellationRequested();

            progress?.Report(new BatchProgress(completed, targets.Length, id, inProgressLabel));
            onLog?.Invoke($"{inProgressLabel} {id} ({completed + 1}/{targets.Length})...");
            _log.Info(LogSource, $"{inProgressLabel} package '{id}'...");

            var itemSucceeded = false;
            string message;

            if (!IsValidPackageId(id))
            {
                message = $"Rejected invalid Winget package ID '{id}'.";
                _log.Warn(LogSource, message);
                onLog?.Invoke(message);
            }
            else
            {
                var args = new List<string> { verb, "--id", id, "-e", "--silent" };
                args.AddRange(NonInteractiveFlags);

                try
                {
                    var result = await _runner.RunAsync("winget", args, onLog, ct).ConfigureAwait(false);
                    if (result.ExitCode == 0)
                    {
                        itemSucceeded = true;
                        message = $"{completedLabel} {id}";
                        _log.Info(LogSource, message);
                    }
                    else
                    {
                        var detail = ExtractFirstNonEmptyLine(result.StandardError)
                            ?? ExtractFirstNonEmptyLine(result.StandardOutput)
                            ?? $"exit code {result.ExitCode}";
                        message = $"Failed to {verb} {id}: {detail}";
                        _log.Warn(LogSource, message);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    message = $"Failed to {verb} {id}: {ex.Message}";
                    _log.Error(LogSource, message, ex);
                    onLog?.Invoke(message);
                }
            }

            if (itemSucceeded)
            {
                succeeded++;
            }
            else
            {
                failed++;
                failedItems.Add(id);
            }

            messages.Add(message);
            completed++;
            progress?.Report(new BatchProgress(completed, targets.Length, id, itemSucceeded ? completedLabel : "Failed"));
        }

        return new BatchOperationResult(succeeded, failed, failedItems, messages);
    }

    private static string? ExtractFirstNonEmptyLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                return trimmed;
            }
        }

        return null;
    }
}
