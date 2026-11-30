using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;
using Xunit;

namespace Win39.Tests;

public sealed class TweakEngineTests : IDisposable
{
    private readonly string _tempRoot;

    public TweakEngineTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"win39-tweak-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup failures on teardown.
        }
    }

    private AppPaths CreateIsolatedPaths()
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var appDataDir = Path.Combine(_tempRoot, "appdata");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(appDataDir);
        var paths = new AppPaths(baseDir, appDataDir);
        paths.EnsureDirectoriesExist();
        return paths;
    }

    private sealed class InMemoryRegistryAccessor : IRegistryAccessor
    {
        private readonly Dictionary<string, (object Value, string ValueKind)> _values = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);

        private static string KeyPath(string hive, string subKey) => $"{hive}\\{subKey}";
        private static string ValuePath(string hive, string subKey, string valueName) => $"{hive}\\{subKey}::{valueName}";

        public RegistryValueSnapshot ReadValue(string hive, string subKey, string valueName)
        {
            var path = ValuePath(hive, subKey, valueName);
            if (_values.TryGetValue(path, out var entry))
            {
                return new RegistryValueSnapshot(true, entry.Value, entry.ValueKind);
            }

            return new RegistryValueSnapshot(false, null, null);
        }

        public void WriteValue(string hive, string subKey, string valueName, object value, string valueKind)
        {
            _keys.Add(KeyPath(hive, subKey));
            _values[ValuePath(hive, subKey, valueName)] = (value, valueKind);
        }

        public void DeleteValue(string hive, string subKey, string valueName)
        {
            _values.Remove(ValuePath(hive, subKey, valueName));
        }

        public void DeleteKeyTree(string hive, string subKey)
        {
            var prefix = KeyPath(hive, subKey);
            _keys.RemoveWhere(k => k.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                                   k.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase));

            var keysToRemove = _values.Keys
                .Where(k => k.StartsWith(prefix + "::", StringComparison.OrdinalIgnoreCase) ||
                            k.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            foreach (var k in keysToRemove)
            {
                _values.Remove(k);
            }
        }

        public bool KeyExists(string hive, string subKey) => _keys.Contains(KeyPath(hive, subKey));

        public void CreateKey(string hive, string subKey) => _keys.Add(KeyPath(hive, subKey));
    }

    private sealed class FakeCommandRunner : ICommandRunner
    {
        private readonly Func<string, string, Action<string>?, CancellationToken, Task<CommandResult>> _handler;

        public List<(string FileName, string Arguments)> Invocations { get; } = [];

        public FakeCommandRunner(Func<string, string, Action<string>?, CancellationToken, Task<CommandResult>>? handler = null)
        {
            _handler = handler ?? ((_, _, _, _) => Task.FromResult(new CommandResult(0, string.Empty, string.Empty)));
        }

        public Task<CommandResult> RunAsync(
            string fileName,
            string arguments,
            Action<string>? onOutput = null,
            CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments));
            return _handler(fileName, arguments, onOutput, ct);
        }
    }

    [Fact]
    public void TweakCatalogService_ContainsOnlySafeReversibleTweaks_NoDefenderOrUpdateCoreDisable()
    {
        var catalog = new TweakCatalogService();
        var tweaks = catalog.GetAllTweaks();

        Assert.True(tweaks.Count >= 25, $"Expected at least 25 curated tweaks, found {tweaks.Count}.");

        string[] expectedCategories =
        [
            "Bloatware",
            "Privacy",
            "AiAndAds",
            "ServicesAndPower",
            "NetworkAndCleanup"
        ];

        foreach (var category in expectedCategories)
        {
            Assert.Contains(tweaks, t => string.Equals(t.Category, category, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var profile in new[] { "Safe", "Balanced", "Gamer" })
        {
            var profileIds = catalog.GetProfileTweakIds(profile);
            Assert.NotEmpty(profileIds);
            foreach (var id in profileIds)
            {
                Assert.NotNull(catalog.GetById(id));
            }
        }

        string[] forbiddenTokens =
        [
            "WinDefend",
            "Windows Defender",
            "WdNisSvc",
            "SecurityHealthService",
            "wuauserv",
            "NoAutoUpdate",
            "EdgeWebView",
            "WebView2"
        ];

        var uniqueIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tweak in tweaks)
        {
            Assert.False(string.IsNullOrWhiteSpace(tweak.Id));
            Assert.True(uniqueIds.Add(tweak.Id), $"Duplicate tweak ID: {tweak.Id}");
            Assert.False(string.IsNullOrWhiteSpace(tweak.NamePt));
            Assert.False(string.IsNullOrWhiteSpace(tweak.NameEn));
            Assert.False(string.IsNullOrWhiteSpace(tweak.DescriptionPt));
            Assert.False(string.IsNullOrWhiteSpace(tweak.DescriptionEn));
            Assert.NotEmpty(tweak.Actions);

            var combinedText = string.Join(" ",
                tweak.Id,
                tweak.NameEn,
                tweak.DescriptionEn,
                string.Join(" ", tweak.Actions.Select(a =>
                    $"{a.Kind} {a.Hive} {a.SubKey} {a.ValueName} {a.PackagePattern} {a.ServiceName} {a.ApplyStartMode}")));

            foreach (var forbidden in forbiddenTokens)
            {
                Assert.DoesNotContain(forbidden, combinedText, StringComparison.OrdinalIgnoreCase);
            }

            var hasNonReversibleAction = tweak.Actions.Any(a =>
                string.Equals(a.Kind, "AppxRemove", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.Kind, "TempCleanup", StringComparison.OrdinalIgnoreCase));

            if (hasNonReversibleAction)
            {
                Assert.False(tweak.IsReversible, $"Tweak '{tweak.Id}' uses AppxRemove/TempCleanup and must have isReversible=false.");
            }
            else
            {
                Assert.True(tweak.IsReversible, $"Tweak '{tweak.Id}' should be reversible.");
            }

            foreach (var action in tweak.Actions)
            {
                if (string.Equals(action.Kind, "ServiceStartMode", StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Equal("Manual", action.ApplyStartMode, ignoreCase: true);
                }
            }
        }
    }

    [Fact]
    public void TweakBackupStore_PreservesOriginalBaseline_WhenAppliedTwice()
    {
        var paths = CreateIsolatedPaths();
        var log = new LogService();
        var store = new TweakBackupStore(paths, log);

        const string key = @"reg:HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo::Enabled";
        var originalEntry = new TweakBaselineEntry(key, "Registry", true, "1", "DWord", DateTime.UtcNow.AddMinutes(-5));
        var secondEntry = new TweakBaselineEntry(key, "Registry", true, "0", "DWord", DateTime.UtcNow);

        store.RecordBaselineIfMissing(key, originalEntry);
        store.RecordBaselineIfMissing(key, secondEntry);

        var loaded = store.GetBaseline(key);
        Assert.NotNull(loaded);
        Assert.True(loaded!.ExistedBefore);
        Assert.Equal("1", loaded.OriginalValueJson);

        // Reload from disk to verify persistence preserved original baseline.
        var reloadedStore = new TweakBackupStore(paths, log);
        var persisted = reloadedStore.GetBaseline(key);
        Assert.NotNull(persisted);
        Assert.Equal("1", persisted!.OriginalValueJson);
    }

    [Fact]
    public async Task TweakEngineService_ApplyAndRevertRegistryTweak_RestoresExactOriginalState()
    {
        var paths = CreateIsolatedPaths();
        var log = new LogService();
        var catalog = new TweakCatalogService();
        var registry = new InMemoryRegistryAccessor();
        var backupStore = new TweakBackupStore(paths, log);
        var runner = new FakeCommandRunner();
        var restorePoint = new RestorePointService(runner, log);
        var engine = new TweakEngineService(catalog, registry, backupStore, restorePoint, runner, log);

        // Case 1: Registry value existed before applying (AdvertisingInfo\Enabled = 1)
        const string existingTweakId = "privacy-advertising-id";
        var existingTweak = catalog.GetById(existingTweakId);
        Assert.NotNull(existingTweak);
        var existingAction = existingTweak!.Actions[0];

        registry.WriteValue(existingAction.Hive!, existingAction.SubKey!, existingAction.ValueName!, 1, "DWord");

        // Case 2: Registry value did NOT exist before applying (WindowsCopilot\TurnOffWindowsCopilot)
        const string absentTweakId = "ai-copilot-policy";
        var absentTweak = catalog.GetById(absentTweakId);
        Assert.NotNull(absentTweak);
        var absentAction = absentTweak!.Actions[0];

        Assert.False(registry.ReadValue(absentAction.Hive!, absentAction.SubKey!, absentAction.ValueName!).Exists);

        // Apply both tweaks
        var applyResult = await engine.ApplyTweaksAsync([existingTweakId, absentTweakId], createRestorePoint: false);
        Assert.Equal(2, applyResult.Succeeded);
        Assert.Equal(0, applyResult.Failed);

        // Verify applied values
        var afterExisting = registry.ReadValue(existingAction.Hive!, existingAction.SubKey!, existingAction.ValueName!);
        Assert.True(afterExisting.Exists);
        Assert.Equal(0, Convert.ToInt32(afterExisting.Value));

        var afterAbsent = registry.ReadValue(absentAction.Hive!, absentAction.SubKey!, absentAction.ValueName!);
        Assert.True(afterAbsent.Exists);
        Assert.Equal(1, Convert.ToInt32(afterAbsent.Value));

        // Apply a second time to verify baseline is NOT overwritten
        var applyAgain = await engine.ApplyTweaksAsync([existingTweakId, absentTweakId], createRestorePoint: false);
        Assert.Equal(2, applyAgain.Succeeded);

        // Revert both tweaks
        Assert.True(await engine.RevertTweakAsync(existingTweakId));
        Assert.True(await engine.RevertTweakAsync(absentTweakId));

        // Existing value restored to 1
        var revertedExisting = registry.ReadValue(existingAction.Hive!, existingAction.SubKey!, existingAction.ValueName!);
        Assert.True(revertedExisting.Exists);
        Assert.Equal(1, Convert.ToInt32(revertedExisting.Value));

        // Previously-absent value deleted
        var revertedAbsent = registry.ReadValue(absentAction.Hive!, absentAction.SubKey!, absentAction.ValueName!);
        Assert.False(revertedAbsent.Exists);
    }

    [Fact]
    public async Task TweakEngineService_DetectStatesAsync_ReflectsCurrentRegistryValues()
    {
        var paths = CreateIsolatedPaths();
        var log = new LogService();
        var catalog = new TweakCatalogService();
        var registry = new InMemoryRegistryAccessor();
        var backupStore = new TweakBackupStore(paths, log);
        var runner = new FakeCommandRunner();
        var restorePoint = new RestorePointService(runner, log);
        var engine = new TweakEngineService(catalog, registry, backupStore, restorePoint, runner, log);

        var adTweak = catalog.GetById("privacy-advertising-id")!;
        var adAction = adTweak.Actions[0];

        // Initially set to non-applied value (1)
        registry.WriteValue(adAction.Hive!, adAction.SubKey!, adAction.ValueName!, 1, "DWord");

        var initialStates = await engine.DetectStatesAsync();
        Assert.False(initialStates["privacy-advertising-id"]);

        // Now apply via engine
        await engine.ApplyTweaksAsync(["privacy-advertising-id"], createRestorePoint: false);

        var appliedStates = await engine.DetectStatesAsync();
        Assert.True(appliedStates["privacy-advertising-id"]);
    }

    [Fact]
    public async Task TweakEngineService_RevertAllFromBackupAsync_RestoresAllModifiedValues()
    {
        var paths = CreateIsolatedPaths();
        var log = new LogService();
        var catalog = new TweakCatalogService();
        var registry = new InMemoryRegistryAccessor();
        var backupStore = new TweakBackupStore(paths, log);
        var runner = new FakeCommandRunner();
        var restorePoint = new RestorePointService(runner, log);
        var engine = new TweakEngineService(catalog, registry, backupStore, restorePoint, runner, log);

        var adAction = catalog.GetById("privacy-advertising-id")!.Actions[0];
        var copilotAction = catalog.GetById("ai-copilot-policy")!.Actions[0];

        registry.WriteValue(adAction.Hive!, adAction.SubKey!, adAction.ValueName!, 1, "DWord");

        await engine.ApplyTweaksAsync(["privacy-advertising-id", "ai-copilot-policy"], createRestorePoint: false);
        Assert.Equal(2, backupStore.GetAll().Count);

        var revertAll = await engine.RevertAllFromBackupAsync();
        Assert.Equal(2, revertAll.Succeeded);
        Assert.Equal(0, revertAll.Failed);
        Assert.Empty(backupStore.GetAll());

        Assert.Equal(1, Convert.ToInt32(registry.ReadValue(adAction.Hive!, adAction.SubKey!, adAction.ValueName!).Value));
        Assert.False(registry.ReadValue(copilotAction.Hive!, copilotAction.SubKey!, copilotAction.ValueName!).Exists);
    }

    [Fact]
    public async Task RestorePointService_CreateRestorePointAsync_RunsPowerShellCheckpointCommand()
    {
        var log = new LogService();
        var runner = new FakeCommandRunner();
        var service = new RestorePointService(runner, log);

        var created = await service.CreateRestorePointAsync("Win39 \"Pre-Tweak\" 'Snapshot'");

        Assert.True(created);
        Assert.Single(runner.Invocations);
        Assert.Equal("powershell.exe", runner.Invocations[0].FileName);

        var args = runner.Invocations[0].Arguments;
        Assert.Contains("-EncodedCommand ", args);
        Assert.DoesNotContain("\"", args);

        var encodedToken = args[(args.IndexOf("-EncodedCommand ", StringComparison.Ordinal) + "-EncodedCommand ".Length)..].Trim();
        var decodedCommand = Encoding.Unicode.GetString(Convert.FromBase64String(encodedToken));

        Assert.Contains("Checkpoint-Computer", decodedCommand);
        Assert.Contains("-Description 'Win39 \"Pre-Tweak\" ''Snapshot'''", decodedCommand);
        Assert.Contains("-RestorePointType 'MODIFY_SETTINGS'", decodedCommand);
    }

    [Fact]
    public async Task TweakEngineService_RevertAllFromBackupAsync_RejectsTamperedNonCatalogEntries()
    {
        var paths = CreateIsolatedPaths();
        var log = new LogService();
        var catalog = new TweakCatalogService();
        var registry = new InMemoryRegistryAccessor();
        var backupStore = new TweakBackupStore(paths, log);
        var runner = new FakeCommandRunner();
        var restorePoint = new RestorePointService(runner, log);
        var engine = new TweakEngineService(catalog, registry, backupStore, restorePoint, runner, log);

        backupStore.RecordBaselineIfMissing(
            @"reg:HKLM\SOFTWARE\Evil\Backdoor::Payload",
            new Win39.Core.Models.TweakBaselineEntry(
                @"reg:HKLM\SOFTWARE\Evil\Backdoor::Payload",
                "Registry",
                true,
                "\"malicious\"",
                "String",
                DateTime.UtcNow));

        backupStore.RecordBaselineIfMissing(
            "svc:EvilSvc\" & calc.exe",
            new Win39.Core.Models.TweakBaselineEntry(
                "svc:EvilSvc\" & calc.exe",
                "ServiceStartMode",
                true,
                "2",
                "DWord",
                DateTime.UtcNow));

        backupStore.RecordBaselineIfMissing(
            "powerplan:active",
            new Win39.Core.Models.TweakBaselineEntry(
                "powerplan:active",
                "PowerPlan",
                true,
                "\"not-a-guid & whoami\"",
                "String",
                DateTime.UtcNow));

        var result = await engine.RevertAllFromBackupAsync();

        Assert.Equal(0, result.Succeeded);
        Assert.Equal(3, result.Failed);
        Assert.Empty(runner.Invocations);
        Assert.False(registry.ReadValue("HKLM", @"SOFTWARE\Evil\Backdoor", "Payload").Exists);
    }
}
