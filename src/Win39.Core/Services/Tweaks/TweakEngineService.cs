using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Tweaks;

public sealed partial class TweakEngineService
{
    private const string LogSource = nameof(TweakEngineService);

    [GeneratedRegex("^[A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeServiceNameRegex();

    private static readonly HashSet<string> ProtectedServices = new(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend",
        "WdNisSvc",
        "Sense",
        "SecurityHealthService",
        "wuauserv",
        "TrustedInstaller",
        "EventLog",
        "RpcSs",
        "Dhcp",
        "Dnscache"
    };

    private static readonly string[] ProtectedAppxPatterns =
    [
        "EdgeWebView",
        "WebView2",
        "WindowsStore",
        "SecHealthUI",
        "Defender"
    ];

    private readonly TweakCatalogService _catalog;
    private readonly IRegistryAccessor _registry;
    private readonly TweakBackupStore _backupStore;
    private readonly RestorePointService _restorePoint;
    private readonly ICommandRunner _runner;
    private readonly ILogService _log;

    public TweakEngineService(
        TweakCatalogService catalog,
        IRegistryAccessor registry,
        TweakBackupStore backupStore,
        RestorePointService restorePoint,
        ICommandRunner runner,
        ILogService log)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _backupStore = backupStore ?? throw new ArgumentNullException(nameof(backupStore));
        _restorePoint = restorePoint ?? throw new ArgumentNullException(nameof(restorePoint));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public IReadOnlyList<TweakItem> GetAllTweaks() => _catalog.GetAllTweaks();

    public Task<IReadOnlyDictionary<string, bool>> DetectStatesAsync(CancellationToken ct = default)
    {
        var states = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (var tweak in _catalog.GetAllTweaks())
        {
            ct.ThrowIfCancellationRequested();
            states[tweak.Id] = DetectTweakApplied(tweak);
        }

        return Task.FromResult<IReadOnlyDictionary<string, bool>>(states);
    }

    public async Task<BatchOperationResult> ApplyTweaksAsync(
        IEnumerable<string> tweakIds,
        bool createRestorePoint = true,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tweakIds);

        var distinctIds = tweakIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var succeeded = 0;
        var failed = 0;
        var failedItems = new List<string>();
        var messages = new List<string>();

        if (distinctIds.Length == 0)
        {
            return new BatchOperationResult(0, 0, failedItems, messages);
        }

        if (createRestorePoint)
        {
            var rpCreated = await _restorePoint
                .CreateRestorePointAsync("Win39 Tweaks Baseline", onLog, ct)
                .ConfigureAwait(false);
            messages.Add(rpCreated
                ? "Created Windows System Restore Point."
                : "Skipped or failed to create Windows System Restore Point; continuing with backup store.");
        }

        foreach (var tweakId in distinctIds)
        {
            ct.ThrowIfCancellationRequested();

            var tweak = _catalog.GetById(tweakId);
            if (tweak is null)
            {
                failed++;
                failedItems.Add(tweakId);
                var msg = $"Unknown tweak ID '{tweakId}'.";
                messages.Add(msg);
                _log.Warn(LogSource, msg);
                onLog?.Invoke(msg);
                continue;
            }

            try
            {
                onLog?.Invoke($"Applying tweak: {tweak.NameEn} ({tweak.Id})");
                foreach (var action in tweak.Actions)
                {
                    await ApplyActionAsync(action, onLog, ct).ConfigureAwait(false);
                }

                succeeded++;
                var okMsg = $"Applied tweak '{tweak.Id}'.";
                messages.Add(okMsg);
                _log.Info(LogSource, okMsg);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                failedItems.Add(tweak.Id);
                var errMsg = $"Failed to apply tweak '{tweak.Id}': {ex.Message}";
                messages.Add(errMsg);
                _log.Error(LogSource, $"Failed to apply tweak '{tweak.Id}'.", ex);
                onLog?.Invoke(errMsg);
            }
        }

        return new BatchOperationResult(succeeded, failed, failedItems, messages);
    }

    public async Task<bool> RevertTweakAsync(
        string tweakId,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tweakId))
        {
            return false;
        }

        var tweak = _catalog.GetById(tweakId);
        if (tweak is null)
        {
            _log.Warn(LogSource, $"Cannot revert unknown tweak '{tweakId}'.");
            return false;
        }

        try
        {
            onLog?.Invoke($"Reverting tweak: {tweak.NameEn} ({tweak.Id})");
            for (var i = tweak.Actions.Length - 1; i >= 0; i--)
            {
                ct.ThrowIfCancellationRequested();
                await RevertActionAsync(tweak.Actions[i], onLog, ct).ConfigureAwait(false);
            }

            _log.Info(LogSource, $"Reverted tweak '{tweak.Id}'.");
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, $"Failed to revert tweak '{tweak.Id}'.", ex);
            onLog?.Invoke($"Failed to revert '{tweak.Id}': {ex.Message}");
            return false;
        }
    }

    public async Task<BatchOperationResult> RevertAllFromBackupAsync(
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        var snapshot = _backupStore.GetAll();
        var succeeded = 0;
        var failed = 0;
        var failedItems = new List<string>();
        var messages = new List<string>();

        foreach (var (key, entry) in snapshot)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await RevertBaselineEntryAsync(entry, onLog, ct).ConfigureAwait(false);
                _backupStore.RemoveBaseline(key);
                succeeded++;
                messages.Add($"Reverted baseline '{key}'.");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                failedItems.Add(key);
                var msg = $"Failed to revert baseline '{key}': {ex.Message}";
                messages.Add(msg);
                _log.Error(LogSource, $"Failed to revert baseline '{key}'.", ex);
                onLog?.Invoke(msg);
            }
        }

        return new BatchOperationResult(succeeded, failed, failedItems, messages);
    }

    private bool DetectTweakApplied(TweakItem tweak)
    {
        if (tweak.Actions.Length == 0)
        {
            return false;
        }

        var hasDetectableAction = false;
        foreach (var action in tweak.Actions)
        {
            switch (action.Kind)
            {
                case "Registry":
                    hasDetectableAction = true;
                    if (!IsRegistryActionApplied(action))
                    {
                        return false;
                    }
                    break;

                case "ServiceStartMode":
                    hasDetectableAction = true;
                    if (!IsServiceActionApplied(action))
                    {
                        return false;
                    }
                    break;

                default:
                    // AppxRemove, PowerPlan, TempCleanup are not probed synchronously during state scan.
                    return false;
            }
        }

        return hasDetectableAction;
    }

    private bool IsRegistryActionApplied(TweakAction action)
    {
        if (string.IsNullOrWhiteSpace(action.Hive) || string.IsNullOrWhiteSpace(action.SubKey))
        {
            return false;
        }

        var snapshot = _registry.ReadValue(action.Hive, action.SubKey, action.ValueName ?? string.Empty);
        if (!snapshot.Exists || snapshot.Value is null || action.ApplyValue is null)
        {
            return false;
        }

        var kind = action.ValueKind ?? snapshot.ValueKind ?? "String";
        return kind.ToUpperInvariant() switch
        {
            "DWORD" or "REG_DWORD" => TryToInt32(snapshot.Value, out var curInt) &&
                                      int.TryParse(action.ApplyValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetInt) &&
                                      curInt == targetInt,
            "QWORD" or "REG_QWORD" => TryToInt64(snapshot.Value, out var curLong) &&
                                      long.TryParse(action.ApplyValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetLong) &&
                                      curLong == targetLong,
            _ => string.Equals(
                Convert.ToString(snapshot.Value, CultureInfo.InvariantCulture),
                action.ApplyValue,
                StringComparison.OrdinalIgnoreCase)
        };
    }

    private bool IsServiceActionApplied(TweakAction action)
    {
        if (string.IsNullOrWhiteSpace(action.ServiceName))
        {
            return false;
        }

        var snapshot = _registry.ReadValue("HKLM", $"SYSTEM\\CurrentControlSet\\Services\\{action.ServiceName}", "Start");
        if (!snapshot.Exists || !TryToInt32(snapshot.Value, out var currentStart))
        {
            return false;
        }

        var expectedStart = StartModeToRegistryValue(action.ApplyStartMode ?? "Manual");
        return currentStart == expectedStart;
    }

    private async Task ApplyActionAsync(TweakAction action, Action<string>? onLog, CancellationToken ct)
    {
        switch (action.Kind)
        {
            case "Registry":
                ApplyRegistryAction(action);
                break;

            case "ServiceStartMode":
                await ApplyServiceStartModeAsync(action, onLog, ct).ConfigureAwait(false);
                break;

            case "AppxRemove":
                await ApplyAppxRemoveAsync(action, onLog, ct).ConfigureAwait(false);
                break;

            case "PowerPlan":
                await ApplyPowerPlanAsync(action, onLog, ct).ConfigureAwait(false);
                break;

            case "TempCleanup":
                await ApplyTempCleanupAsync(action, onLog, ct).ConfigureAwait(false);
                break;

            default:
                throw new NotSupportedException($"Unsupported tweak action kind '{action.Kind}'.");
        }
    }

    private void ApplyRegistryAction(TweakAction action)
    {
        var hive = action.Hive ?? throw new InvalidOperationException("Registry action missing Hive.");
        var subKey = action.SubKey ?? throw new InvalidOperationException("Registry action missing SubKey.");
        var valueName = action.ValueName ?? string.Empty;
        var valueKind = action.ValueKind ?? "DWord";
        var applyValue = action.ApplyValue ?? throw new InvalidOperationException("Registry action missing ApplyValue.");

        var key = BuildRegistryBackupKey(hive, subKey, valueName);
        var current = _registry.ReadValue(hive, subKey, valueName);
        var originalJson = current.Exists ? JsonSerializer.Serialize(current.Value) : null;

        _backupStore.RecordBaselineIfMissing(
            key,
            new TweakBaselineEntry(key, "Registry", current.Exists, originalJson, current.ValueKind, DateTime.UtcNow));

        var typedValue = ParseApplyValue(applyValue, valueKind);
        _registry.WriteValue(hive, subKey, valueName, typedValue, valueKind);
    }

    private async Task ApplyServiceStartModeAsync(TweakAction action, Action<string>? onLog, CancellationToken ct)
    {
        var serviceName = action.ServiceName ?? throw new InvalidOperationException("ServiceStartMode action missing ServiceName.");
        if (ProtectedServices.Contains(serviceName))
        {
            throw new InvalidOperationException($"Refusing to modify protected Windows service '{serviceName}'.");
        }

        var targetMode = action.ApplyStartMode ?? "Manual";
        if (!string.Equals(targetMode, "Manual", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"ServiceStartMode only allows 'Manual' startup; requested '{targetMode}'.");
        }

        var subKey = $"SYSTEM\\CurrentControlSet\\Services\\{serviceName}";
        var current = _registry.ReadValue("HKLM", subKey, "Start");
        var backupKey = $"svc:{serviceName}";
        var originalJson = current.Exists ? JsonSerializer.Serialize(current.Value) : null;

        _backupStore.RecordBaselineIfMissing(
            backupKey,
            new TweakBaselineEntry(backupKey, "ServiceStartMode", current.Exists, originalJson, current.ValueKind ?? "DWord", DateTime.UtcNow));

        var result = await _runner.RunAsync("sc.exe", $"config \"{serviceName}\" start= demand", onLog, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"sc.exe failed for '{serviceName}' with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }
    }

    private async Task ApplyAppxRemoveAsync(TweakAction action, Action<string>? onLog, CancellationToken ct)
    {
        var pattern = action.PackagePattern ?? throw new InvalidOperationException("AppxRemove action missing PackagePattern.");
        if (ProtectedAppxPatterns.Any(p => pattern.Contains(p, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Refusing to remove protected Appx package pattern '{pattern}'.");
        }

        var backupKey = $"appx:{pattern}";
        _backupStore.RecordBaselineIfMissing(
            backupKey,
            new TweakBaselineEntry(backupKey, "AppxRemove", true, JsonSerializer.Serialize(pattern), "String", DateTime.UtcNow));

        var escaped = pattern.Replace("'", "''", StringComparison.Ordinal);
        var command = $"Get-AppxPackage -Name '*{escaped}*' | Remove-AppxPackage -ErrorAction SilentlyContinue";
        var encodedCommand = Convert.ToBase64String(global::System.Text.Encoding.Unicode.GetBytes(command));
        var result = await _runner.RunAsync(
            "powershell.exe",
            ["-NoProfile", "-NonInteractive", "-EncodedCommand", encodedCommand],
            onLog,
            ct).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"Appx removal failed for '{pattern}' (exit {result.ExitCode}): {result.StandardError.Trim()}");
        }
    }

    private async Task ApplyPowerPlanAsync(TweakAction action, Action<string>? onLog, CancellationToken ct)
    {
        var targetGuid = action.PowerPlanGuid ?? throw new InvalidOperationException("PowerPlan action missing PowerPlanGuid.");

        var query = await _runner.RunAsync("powercfg.exe", "/getactivescheme", null, ct).ConfigureAwait(false);
        var match = GuidRegex().Match(query.StandardOutput ?? string.Empty);
        var originalGuid = match.Success ? match.Value : null;

        const string backupKey = "powerplan:active";
        _backupStore.RecordBaselineIfMissing(
            backupKey,
            new TweakBaselineEntry(
                backupKey,
                "PowerPlan",
                originalGuid is not null,
                originalGuid is not null ? JsonSerializer.Serialize(originalGuid) : null,
                "String",
                DateTime.UtcNow));

        var setResult = await _runner.RunAsync("powercfg.exe", $"/setactive {targetGuid}", onLog, ct).ConfigureAwait(false);
        if (setResult.ExitCode != 0)
        {
            throw new InvalidOperationException($"powercfg failed to set scheme '{targetGuid}' (exit {setResult.ExitCode}).");
        }
    }

    private async Task ApplyTempCleanupAsync(TweakAction action, Action<string>? onLog, CancellationToken ct)
    {
        var target = action.CleanupTarget ?? string.Empty;
        switch (target)
        {
            case "DnsCache":
                var dns = await _runner.RunAsync("ipconfig.exe", "/flushdns", onLog, ct).ConfigureAwait(false);
                if (dns.ExitCode != 0)
                {
                    throw new InvalidOperationException($"ipconfig /flushdns failed with exit code {dns.ExitCode}.");
                }
                break;

            case "UserTemp":
                CleanDirectoryBestEffort(Path.GetTempPath(), onLog, ct);
                break;

            case "WindowsTemp":
                var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (!string.IsNullOrWhiteSpace(winDir))
                {
                    CleanDirectoryBestEffort(Path.Combine(winDir, "Temp"), onLog, ct);
                }
                break;

            default:
                throw new NotSupportedException($"Unsupported cleanup target '{target}'.");
        }
    }

    private async Task RevertActionAsync(TweakAction action, Action<string>? onLog, CancellationToken ct)
    {
        switch (action.Kind)
        {
            case "Registry":
            {
                var hive = action.Hive ?? throw new InvalidOperationException("Registry action missing Hive.");
                var subKey = action.SubKey ?? throw new InvalidOperationException("Registry action missing SubKey.");
                var valueName = action.ValueName ?? string.Empty;
                var key = BuildRegistryBackupKey(hive, subKey, valueName);
                var baseline = _backupStore.GetBaseline(key);

                if (baseline is not null)
                {
                    RevertRegistryFromBaseline(hive, subKey, valueName, baseline);
                    _backupStore.RemoveBaseline(key);
                }
                else if (action.RevertValue is not null)
                {
                    var kind = action.ValueKind ?? "DWord";
                    _registry.WriteValue(hive, subKey, valueName, ParseApplyValue(action.RevertValue, kind), kind);
                }
                else
                {
                    _registry.DeleteValue(hive, subKey, valueName);
                }
                break;
            }

            case "ServiceStartMode":
            {
                var serviceName = action.ServiceName ?? throw new InvalidOperationException("ServiceStartMode action missing ServiceName.");
                var key = $"svc:{serviceName}";
                var baseline = _backupStore.GetBaseline(key);
                var scStartMode = "auto";
                if (baseline is { ExistedBefore: true, OriginalValueJson: not null })
                {
                    var originalStart = DeserializeRegistryValue(baseline.OriginalValueJson, baseline.ValueKind ?? "DWord");
                    if (TryToInt32(originalStart, out var startInt))
                    {
                        scStartMode = RegistryStartValueToScMode(startInt);
                    }
                }
                else if (!string.IsNullOrWhiteSpace(action.RevertStartMode))
                {
                    scStartMode = StartModeToScMode(action.RevertStartMode);
                }

                var result = await _runner.RunAsync("sc.exe", $"config \"{serviceName}\" start= {scStartMode}", onLog, ct).ConfigureAwait(false);
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException($"sc.exe revert failed for '{serviceName}' (exit {result.ExitCode}).");
                }

                _backupStore.RemoveBaseline(key);
                break;
            }

            case "PowerPlan":
            {
                const string key = "powerplan:active";
                var baseline = _backupStore.GetBaseline(key);
                var guid = baseline is { ExistedBefore: true, OriginalValueJson: not null }
                    ? JsonSerializer.Deserialize<string>(baseline.OriginalValueJson)
                    : "381b4222-f694-41f0-9685-ff5bb260df2e"; // Balanced fallback

                if (!string.IsNullOrWhiteSpace(guid))
                {
                    var result = await _runner.RunAsync("powercfg.exe", $"/setactive {guid}", onLog, ct).ConfigureAwait(false);
                    if (result.ExitCode != 0)
                    {
                        throw new InvalidOperationException($"powercfg revert failed for '{guid}' (exit {result.ExitCode}).");
                    }
                }

                _backupStore.RemoveBaseline(key);
                break;
            }

            case "AppxRemove":
            {
                var pattern = action.PackagePattern ?? string.Empty;
                var key = $"appx:{pattern}";
                onLog?.Invoke($"Appx package '{pattern}' can be reinstalled from Microsoft Store if needed.");
                _backupStore.RemoveBaseline(key);
                break;
            }

            case "TempCleanup":
                // One-shot cleanup; nothing to restore.
                break;
        }
    }

    private async Task RevertBaselineEntryAsync(TweakBaselineEntry entry, Action<string>? onLog, CancellationToken ct)
    {
        switch (entry.Kind)
        {
            case "Registry":
            {
                if (!TryParseRegistryBackupKey(entry.Key, out var hive, out var subKey, out var valueName))
                {
                    throw new InvalidOperationException($"Malformed registry backup key '{entry.Key}'.");
                }

                if (!IsCatalogRegistryTarget(hive, subKey, valueName))
                {
                    throw new InvalidOperationException(
                        $"Refusing to revert registry key '{entry.Key}' because it is not in the tweaks catalog.");
                }

                RevertRegistryFromBaseline(hive, subKey, valueName, entry);
                break;
            }

            case "ServiceStartMode":
            {
                var serviceName = entry.Key.StartsWith("svc:", StringComparison.OrdinalIgnoreCase)
                    ? entry.Key[4..]
                    : entry.Key;
                if (!SafeServiceNameRegex().IsMatch(serviceName) || !IsCatalogServiceTarget(serviceName))
                {
                    throw new InvalidOperationException(
                        $"Refusing to revert service '{serviceName}' because it is invalid or not in the tweaks catalog.");
                }

                var scMode = "auto";
                if (entry.ExistedBefore && entry.OriginalValueJson is not null)
                {
                    var val = DeserializeRegistryValue(entry.OriginalValueJson, entry.ValueKind ?? "DWord");
                    if (TryToInt32(val, out var startInt))
                    {
                        scMode = RegistryStartValueToScMode(startInt);
                    }
                }

                var result = await _runner.RunAsync("sc.exe", $"config \"{serviceName}\" start= {scMode}", onLog, ct).ConfigureAwait(false);
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException($"sc.exe revert failed for '{serviceName}' (exit {result.ExitCode}).");
                }
                break;
            }

            case "PowerPlan":
            {
                var guid = entry.ExistedBefore && entry.OriginalValueJson is not null
                    ? JsonSerializer.Deserialize<string>(entry.OriginalValueJson)
                    : null;
                if (!string.IsNullOrWhiteSpace(guid))
                {
                    if (!Guid.TryParse(guid, out var parsedGuid))
                    {
                        throw new InvalidOperationException($"Refusing to revert invalid power plan GUID '{guid}'.");
                    }

                    var canonicalGuid = parsedGuid.ToString("D");
                    var result = await _runner.RunAsync("powercfg.exe", $"/setactive {canonicalGuid}", onLog, ct).ConfigureAwait(false);
                    if (result.ExitCode != 0)
                    {
                        throw new InvalidOperationException($"powercfg revert failed for '{canonicalGuid}' (exit {result.ExitCode}).");
                    }
                }
                break;
            }

            case "AppxRemove":
                onLog?.Invoke($"Baseline '{entry.Key}' cleared (reinstall from Microsoft Store if needed).");
                break;
        }
    }

    private bool IsCatalogRegistryTarget(string hive, string subKey, string valueName)
    {
        foreach (var tweak in _catalog.GetAllTweaks())
        {
            foreach (var action in tweak.Actions)
            {
                if (!string.Equals(action.Kind, "Registry", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(action.Hive, hive, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(action.SubKey, subKey, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(action.ValueName ?? string.Empty, valueName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsCatalogServiceTarget(string serviceName)
    {
        foreach (var tweak in _catalog.GetAllTweaks())
        {
            foreach (var action in tweak.Actions)
            {
                if (string.Equals(action.Kind, "ServiceStartMode", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(action.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void RevertRegistryFromBaseline(string hive, string subKey, string valueName, TweakBaselineEntry baseline)
    {
        if (!baseline.ExistedBefore)
        {
            _registry.DeleteValue(hive, subKey, valueName);
            return;
        }

        var kind = baseline.ValueKind ?? "String";
        var originalValue = DeserializeRegistryValue(baseline.OriginalValueJson, kind);
        if (originalValue is null)
        {
            _registry.DeleteValue(hive, subKey, valueName);
            return;
        }

        _registry.WriteValue(hive, subKey, valueName, originalValue, kind);
    }

    private static string BuildRegistryBackupKey(string hive, string subKey, string valueName) =>
        $"reg:{hive}\\{subKey}::{valueName}";

    private static bool TryParseRegistryBackupKey(string key, out string hive, out string subKey, out string valueName)
    {
        hive = string.Empty;
        subKey = string.Empty;
        valueName = string.Empty;

        if (!key.StartsWith("reg:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var body = key[4..];
        var sepIdx = body.LastIndexOf("::", StringComparison.Ordinal);
        if (sepIdx <= 0)
        {
            return false;
        }

        var pathPart = body[..sepIdx];
        valueName = body[(sepIdx + 2)..];

        var slashIdx = pathPart.IndexOf('\\');
        if (slashIdx <= 0 || slashIdx >= pathPart.Length - 1)
        {
            return false;
        }

        hive = pathPart[..slashIdx];
        subKey = pathPart[(slashIdx + 1)..];
        return true;
    }

    private static object ParseApplyValue(string raw, string valueKind) => valueKind.Trim().ToUpperInvariant() switch
    {
        "DWORD" or "REG_DWORD" => int.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture),
        "QWORD" or "REG_QWORD" => long.Parse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture),
        _ => raw
    };

    private static object? DeserializeRegistryValue(string? json, string valueKind)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return valueKind.Trim().ToUpperInvariant() switch
        {
            "DWORD" or "REG_DWORD" => JsonSerializer.Deserialize<int>(json),
            "QWORD" or "REG_QWORD" => JsonSerializer.Deserialize<long>(json),
            "MULTISTRING" or "REG_MULTI_SZ" => JsonSerializer.Deserialize<string[]>(json),
            "BINARY" or "REG_BINARY" => JsonSerializer.Deserialize<byte[]>(json),
            _ => JsonSerializer.Deserialize<string>(json)
        };
    }

    private static bool TryToInt32(object? value, out int result)
    {
        switch (value)
        {
            case int i:
                result = i;
                return true;
            case long l when l is >= int.MinValue and <= int.MaxValue:
                result = (int)l;
                return true;
            case string s:
                return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
            default:
                result = 0;
                return false;
        }
    }

    private static bool TryToInt64(object? value, out long result)
    {
        switch (value)
        {
            case long l:
                result = l;
                return true;
            case int i:
                result = i;
                return true;
            case string s:
                return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
            default:
                result = 0;
                return false;
        }
    }

    private static int StartModeToRegistryValue(string mode) => mode.Trim().ToUpperInvariant() switch
    {
        "AUTOMATIC" or "AUTO" => 2,
        "MANUAL" or "DEMAND" => 3,
        "DISABLED" => 4,
        _ => 3
    };

    private static string RegistryStartValueToScMode(int startValue) => startValue switch
    {
        2 => "auto",
        3 => "demand",
        4 => "disabled",
        _ => "demand"
    };

    private static string StartModeToScMode(string mode) => mode.Trim().ToUpperInvariant() switch
    {
        "AUTOMATIC" or "AUTO" => "auto",
        "MANUAL" or "DEMAND" => "demand",
        "DISABLED" => "disabled",
        _ => "demand"
    };

    private static void CleanDirectoryBestEffort(string directoryPath, Action<string>? onLog, CancellationToken ct)
    {
        if (!Directory.Exists(directoryPath))
        {
            return;
        }

        var deletedFiles = 0;
        foreach (var file in Directory.EnumerateFiles(directoryPath))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                File.Delete(file);
                deletedFiles++;
            }
            catch
            {
                // Skip locked or in-use files.
            }
        }

        foreach (var dir in Directory.EnumerateDirectories(directoryPath))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Skip locked or in-use directories.
            }
        }

        onLog?.Invoke($"Cleaned {deletedFiles} temporary files in '{directoryPath}'.");
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidRegex();
}
