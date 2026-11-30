using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.Core.Services.Profiles;

public sealed class ProfileService
{
    public const string DefaultSchemaVersion = "1.0";
    private const string LogSource = nameof(ProfileService);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppCatalogService _appCatalog;
    private readonly TweakCatalogService _tweakCatalog;
    private readonly NativePersonalizationService _personalization;
    private readonly WingetService _winget;
    private readonly TweakEngineService _tweakEngine;
    private readonly ILogService _log;

    public ProfileService(
        AppCatalogService appCatalog,
        TweakCatalogService tweakCatalog,
        NativePersonalizationService personalization,
        WingetService winget,
        TweakEngineService tweakEngine,
        ILogService log)
    {
        _appCatalog = appCatalog ?? throw new ArgumentNullException(nameof(appCatalog));
        _tweakCatalog = tweakCatalog ?? throw new ArgumentNullException(nameof(tweakCatalog));
        _personalization = personalization ?? throw new ArgumentNullException(nameof(personalization));
        _winget = winget ?? throw new ArgumentNullException(nameof(winget));
        _tweakEngine = tweakEngine ?? throw new ArgumentNullException(nameof(tweakEngine));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public async Task ExportAsync(string filePath, ProfileData profile, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(profile);
        ct.ThrowIfCancellationRequested();

        var normalized = profile with
        {
            SchemaVersion = string.IsNullOrWhiteSpace(profile.SchemaVersion)
                ? DefaultSchemaVersion
                : profile.SchemaVersion.Trim(),
            Name = string.IsNullOrWhiteSpace(profile.Name)
                ? "Win39 Profile"
                : profile.Name.Trim(),
            CreatedUtc = profile.CreatedUtc == default ? DateTime.UtcNow : profile.CreatedUtc,
            AppIds = profile.AppIds ?? [],
            TweakIds = profile.TweakIds ?? [],
            PersonalizationStates = profile.PersonalizationStates ?? []
        };

        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(normalized, SerializerOptions);
        var tempFile = filePath + ".tmp";

        await File.WriteAllTextAsync(tempFile, json, ct).ConfigureAwait(false);
        File.Move(tempFile, filePath, overwrite: true);

        _log.Info(LogSource, $"Exported profile '{normalized.Name}' to '{filePath}'.");
    }

    public async Task<ProfileLoadResult> ImportAsync(string filePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return new ProfileLoadResult(false, null, [], "Profile file path cannot be empty.");
        }

        if (!File.Exists(filePath))
        {
            var msg = $"Profile file not found: '{filePath}'.";
            _log.Warn(LogSource, msg);
            return new ProfileLoadResult(false, null, [], msg);
        }

        string json;
        try
        {
            json = await File.ReadAllTextAsync(filePath, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var msg = $"Failed to read profile file '{filePath}': {ex.Message}";
            _log.Error(LogSource, msg, ex);
            return new ProfileLoadResult(false, null, [], msg);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            var msg = $"Profile file '{filePath}' is empty.";
            _log.Warn(LogSource, msg);
            return new ProfileLoadResult(false, null, [], msg);
        }

        ProfileData? raw;
        try
        {
            raw = JsonSerializer.Deserialize<ProfileData>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            var msg = $"Invalid profile JSON in '{filePath}': {ex.Message}";
            _log.Warn(LogSource, msg);
            return new ProfileLoadResult(false, null, [], msg);
        }
        catch (Exception ex)
        {
            var msg = $"Failed to parse profile file '{filePath}': {ex.Message}";
            _log.Error(LogSource, msg, ex);
            return new ProfileLoadResult(false, null, [], msg);
        }

        if (raw is null)
        {
            var msg = $"Profile file '{filePath}' did not contain a valid profile object.";
            _log.Warn(LogSource, msg);
            return new ProfileLoadResult(false, null, [], msg);
        }

        var warnings = new List<string>();

        var schemaVersion = string.IsNullOrWhiteSpace(raw.SchemaVersion)
            ? DefaultSchemaVersion
            : raw.SchemaVersion.Trim();

        if (!string.Equals(schemaVersion, DefaultSchemaVersion, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Profile schema version '{schemaVersion}' differs from expected '{DefaultSchemaVersion}'.");
        }

        var name = string.IsNullOrWhiteSpace(raw.Name)
            ? Path.GetFileNameWithoutExtension(filePath)
            : raw.Name.Trim();

        var curatedAppIds = _appCatalog
            .GetCuratedApps()
            .Select(a => a.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var knownPersonalizationIds = _personalization
            .GetItems()
            .Select(p => p.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var validAppIds = new List<string>();
        var seenApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (raw.AppIds is not null)
        {
            foreach (var appId in raw.AppIds)
            {
                if (string.IsNullOrWhiteSpace(appId))
                {
                    warnings.Add("Skipped empty or whitespace app ID entry.");
                    continue;
                }

                var trimmed = appId.Trim();
                if (!WingetService.IsValidPackageId(trimmed))
                {
                    warnings.Add($"Invalid Winget package ID '{trimmed}' was stripped from the profile.");
                    continue;
                }

                if (!seenApps.Add(trimmed))
                {
                    continue;
                }

                if (!curatedAppIds.Contains(trimmed))
                {
                    warnings.Add($"App ID '{trimmed}' is not in the curated catalog; kept as a custom Winget package ID.");
                }

                validAppIds.Add(trimmed);
            }
        }

        var validTweakIds = new List<string>();
        var seenTweaks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (raw.TweakIds is not null)
        {
            foreach (var tweakId in raw.TweakIds)
            {
                if (string.IsNullOrWhiteSpace(tweakId))
                {
                    warnings.Add("Skipped empty or whitespace tweak ID entry.");
                    continue;
                }

                var trimmed = tweakId.Trim();
                if (_tweakCatalog.GetById(trimmed) is null)
                {
                    warnings.Add($"Unknown tweak ID '{trimmed}' was stripped from the profile.");
                    continue;
                }

                if (seenTweaks.Add(trimmed))
                {
                    validTweakIds.Add(trimmed);
                }
            }
        }

        var validPersonalization = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (raw.PersonalizationStates is not null)
        {
            foreach (var (key, value) in raw.PersonalizationStates)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    warnings.Add("Skipped empty or whitespace personalization ID entry.");
                    continue;
                }

                var trimmed = key.Trim();
                if (!knownPersonalizationIds.Contains(trimmed))
                {
                    warnings.Add($"Unknown personalization ID '{trimmed}' was stripped from the profile.");
                    continue;
                }

                validPersonalization[trimmed] = value;
            }
        }

        var sanitized = new ProfileData(
            SchemaVersion: schemaVersion,
            Name: name,
            CreatedUtc: raw.CreatedUtc,
            SkinId: string.IsNullOrWhiteSpace(raw.SkinId) ? null : raw.SkinId.Trim(),
            Language: string.IsNullOrWhiteSpace(raw.Language) ? null : raw.Language.Trim(),
            AppIds: validAppIds,
            TweakIds: validTweakIds,
            PersonalizationStates: validPersonalization);

        foreach (var warning in warnings)
        {
            _log.Warn(LogSource, warning);
        }

        _log.Info(
            LogSource,
            $"Imported profile '{sanitized.Name}' ({validAppIds.Count} apps, {validTweakIds.Count} tweaks, {validPersonalization.Count} personalization items, {warnings.Count} warnings).");

        return new ProfileLoadResult(true, sanitized, warnings, null);
    }

    public IReadOnlyList<string> GetOutOfCatalogAppIds(ProfileData profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var curated = _appCatalog
            .GetCuratedApps()
            .Select(a => a.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return (profile.AppIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id) && !curated.Contains(id.Trim()))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<BatchOperationResult> ApplyProfileAsync(
        ProfileData profile,
        bool createRestorePoint = true,
        IProgress<BatchProgress>? progress = null,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ct.ThrowIfCancellationRequested();

        var appIds = (profile.AppIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var tweakIds = (profile.TweakIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var personalizationEntries = (profile.PersonalizationStates ?? [])
            .Where(kvp => !string.IsNullOrWhiteSpace(kvp.Key))
            .Select(kvp => new KeyValuePair<string, bool>(kvp.Key.Trim(), kvp.Value))
            .ToArray();

        var total = appIds.Length + tweakIds.Length + personalizationEntries.Length;
        if (total == 0)
        {
            return new BatchOperationResult(0, 0, [], []);
        }

        var succeeded = 0;
        var failed = 0;
        var failedItems = new List<string>();
        var messages = new List<string>();
        var completed = 0;

        _log.Info(LogSource, $"Applying profile '{profile.Name}' ({appIds.Length} apps, {tweakIds.Length} tweaks, {personalizationEntries.Length} personalization items).");
        onLog?.Invoke($"Applying profile '{profile.Name}'...");

        if (appIds.Length > 0)
        {
            ct.ThrowIfCancellationRequested();

            var baseCompleted = completed;
            IProgress<BatchProgress>? appProgress = progress is null
                ? null
                : new ForwardingProgress(p =>
                    progress.Report(new BatchProgress(baseCompleted + p.Completed, total, p.CurrentItem, p.Status)));

            var appResult = await _winget.InstallBatchAsync(appIds, appProgress, onLog, ct).ConfigureAwait(false);
            succeeded += appResult.Succeeded;
            failed += appResult.Failed;
            failedItems.AddRange(appResult.FailedItems);
            messages.AddRange(appResult.Messages);
            completed += appIds.Length;
        }

        if (tweakIds.Length > 0)
        {
            ct.ThrowIfCancellationRequested();

            progress?.Report(new BatchProgress(completed, total, tweakIds[0], "Applying tweaks"));

            var tweakResult = await _tweakEngine
                .ApplyTweaksAsync(tweakIds, createRestorePoint, onLog, ct)
                .ConfigureAwait(false);

            succeeded += tweakResult.Succeeded;
            failed += tweakResult.Failed;
            failedItems.AddRange(tweakResult.FailedItems);
            messages.AddRange(tweakResult.Messages);
            completed += tweakIds.Length;

            progress?.Report(new BatchProgress(completed, total, tweakIds[^1], "Tweaks complete"));
        }

        foreach (var (id, enabled) in personalizationEntries)
        {
            ct.ThrowIfCancellationRequested();

            progress?.Report(new BatchProgress(completed, total, id, "Applying personalization"));
            onLog?.Invoke($"Applying personalization '{id}' = {enabled}...");

            var itemSucceeded = false;
            string message;

            try
            {
                await _personalization
                    .ApplyAsync(id, enabled, restartExplorer: false, ct)
                    .ConfigureAwait(false);

                itemSucceeded = true;
                message = $"Applied personalization '{id}' = {enabled}.";
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                message = $"Failed to apply personalization '{id}': {ex.Message}";
                _log.Error(LogSource, message, ex);
                onLog?.Invoke(message);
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
            progress?.Report(new BatchProgress(completed, total, id, itemSucceeded ? "Applied" : "Failed"));
        }

        _log.Info(LogSource, $"Profile '{profile.Name}' completed: {succeeded} succeeded, {failed} failed.");
        return new BatchOperationResult(succeeded, failed, failedItems, messages);
    }

    private sealed class ForwardingProgress(Action<BatchProgress> handler) : IProgress<BatchProgress>
    {
        public void Report(BatchProgress value) => handler(value);
    }
}
