using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;
using Xunit;

namespace Win39.Tests;

public sealed class PersonalizationTests : IDisposable
{
    private readonly string _tempRoot;

    public PersonalizationTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"win39-personalization-tests-{Guid.NewGuid():N}");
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
    public async Task NativePersonalizationService_TogglesClassicContextMenuAndExplorerSettings()
    {
        var paths = CreateIsolatedPaths();
        var log = new LogService();
        var registry = new InMemoryRegistryAccessor();
        var backupStore = new TweakBackupStore(paths, log);
        var explorer = new ExplorerService(log);
        var service = new NativePersonalizationService(registry, backupStore, explorer, log);

        var items = service.GetItems();
        Assert.True(items.Count >= 13, $"Expected at least 13 native personalization items, found {items.Count}.");

        string[] expectedIds =
        [
            "classic-context-menu",
            "taskbar-align-left",
            "hide-widgets",
            "hide-search",
            "hide-taskview",
            "hide-copilot-button",
            "dark-mode-system",
            "dark-mode-apps",
            "show-file-extensions",
            "show-hidden-files",
            "explorer-open-this-pc",
            "explorer-compact-mode",
            "disable-transparency"
        ];

        foreach (var expectedId in expectedIds)
        {
            Assert.Contains(items, item => string.Equals(item.Id, expectedId, StringComparison.Ordinal));
        }

        const string clsidInprocSubKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
        const string explorerAdvancedSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        // Initial state: HideFileExt = 1 (extensions hidden), classic context menu absent
        registry.WriteValue("HKCU", explorerAdvancedSubKey, "HideFileExt", 1, "DWord");

        var initialStates = await service.DetectStatesAsync();
        Assert.False(initialStates["classic-context-menu"]);
        Assert.False(initialStates["show-file-extensions"]);

        // Enable both without restarting explorer
        await service.ApplyAsync("classic-context-menu", enabled: true, restartExplorer: false);
        await service.ApplyAsync("show-file-extensions", enabled: true, restartExplorer: false);

        // Verify registry writes
        Assert.True(registry.KeyExists("HKCU", clsidInprocSubKey));
        var clsidDefaultVal = registry.ReadValue("HKCU", clsidInprocSubKey, string.Empty);
        Assert.True(clsidDefaultVal.Exists);
        Assert.Equal(string.Empty, clsidDefaultVal.Value);

        var hideFileExt = registry.ReadValue("HKCU", explorerAdvancedSubKey, "HideFileExt");
        Assert.True(hideFileExt.Exists);
        Assert.Equal(0, Convert.ToInt32(hideFileExt.Value));

        // Verify baseline backups were recorded
        var hideFileExtBaseline = backupStore.GetBaseline($@"reg:HKCU\{explorerAdvancedSubKey}::HideFileExt");
        Assert.NotNull(hideFileExtBaseline);
        Assert.True(hideFileExtBaseline!.ExistedBefore);
        Assert.Equal("1", hideFileExtBaseline.OriginalValueJson);

        var clsidBaseline = backupStore.GetBaseline($@"reg:HKCU\{clsidInprocSubKey}::");
        Assert.NotNull(clsidBaseline);
        Assert.False(clsidBaseline!.ExistedBefore);

        // Verify DetectStatesAsync reflects enabled state
        var enabledStates = await service.DetectStatesAsync();
        Assert.True(enabledStates["classic-context-menu"]);
        Assert.True(enabledStates["show-file-extensions"]);

        // Disable both and verify state returns to disabled
        await service.ApplyAsync("classic-context-menu", enabled: false, restartExplorer: false);
        await service.ApplyAsync("show-file-extensions", enabled: false, restartExplorer: false);

        Assert.False(registry.KeyExists("HKCU", clsidInprocSubKey));
        Assert.Equal(1, Convert.ToInt32(registry.ReadValue("HKCU", explorerAdvancedSubKey, "HideFileExt").Value));

        var disabledStates = await service.DetectStatesAsync();
        Assert.False(disabledStates["classic-context-menu"]);
        Assert.False(disabledStates["show-file-extensions"]);
    }

    [Fact]
    public void ThirdPartyModService_ReturnsFiveCuratedMods_WithWingetIdsAndCompatibilityWarnings()
    {
        var log = new LogService();
        var runner = new FakeCommandRunner();
        var winget = new WingetService(runner, log);
        var service = new ThirdPartyModService(winget, runner, log);

        var mods = service.GetCuratedMods();
        Assert.Equal(5, mods.Count);

        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["windhawk"] = "RamenSoftware.Windhawk",
            ["translucent-tb"] = "TranslucentTB.TranslucentTB",
            ["explorer-patcher"] = "valinet.ExplorerPatcher",
            ["nilesoft-shell"] = "Nilesoft.Shell",
            ["mica-for-everyone"] = "MicaForEveryone.MicaForEveryone"
        };

        foreach (var (id, wingetId) in expected)
        {
            var mod = Assert.Single(mods, m => string.Equals(m.Id, id, StringComparison.Ordinal));
            Assert.Equal(wingetId, mod.WingetId);
            Assert.StartsWith("https://github.com/", mod.GitHubUrl, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrWhiteSpace(mod.Name));
            Assert.False(string.IsNullOrWhiteSpace(mod.DescriptionPt));
            Assert.False(string.IsNullOrWhiteSpace(mod.DescriptionEn));
            Assert.False(string.IsNullOrWhiteSpace(mod.CompatibilityWarningPt));
            Assert.False(string.IsNullOrWhiteSpace(mod.CompatibilityWarningEn));
        }
    }

    [Fact]
    public async Task ThirdPartyModService_InstallCallsWingetWithExactModPackageId()
    {
        var log = new LogService();
        var runner = new FakeCommandRunner((fileName, args, _, _) =>
        {
            if (args.StartsWith("list ", StringComparison.OrdinalIgnoreCase))
            {
                const string listOutput =
                    "Name         Id                          Version Source\r\n" +
                    "-------------------------------------------------------\r\n" +
                    "Windhawk     RamenSoftware.Windhawk      1.5.1   winget\r\n";
                return Task.FromResult(new CommandResult(0, listOutput, string.Empty));
            }

            return Task.FromResult(new CommandResult(0, "Successfully installed", string.Empty));
        });
        var winget = new WingetService(runner, log);
        var service = new ThirdPartyModService(winget, runner, log);

        var installed = await service.InstallAsync("windhawk");
        Assert.True(installed);
        Assert.Contains(runner.Invocations, inv =>
            string.Equals(inv.FileName, "winget", StringComparison.OrdinalIgnoreCase) &&
            inv.Arguments.Contains("install", StringComparison.OrdinalIgnoreCase) &&
            (inv.Arguments.Contains("--id RamenSoftware.Windhawk", StringComparison.Ordinal) ||
             inv.Arguments.Contains("--id \"RamenSoftware.Windhawk\"", StringComparison.Ordinal)));

        var detected = await service.DetectInstalledAsync();
        Assert.True(detected["windhawk"]);
        Assert.False(detected["translucent-tb"]);

        var uninstalled = await service.UninstallAsync("windhawk");
        Assert.True(uninstalled);
        Assert.Contains(runner.Invocations, inv =>
            string.Equals(inv.FileName, "winget", StringComparison.OrdinalIgnoreCase) &&
            inv.Arguments.Contains("uninstall", StringComparison.OrdinalIgnoreCase) &&
            (inv.Arguments.Contains("--id RamenSoftware.Windhawk", StringComparison.Ordinal) ||
             inv.Arguments.Contains("--id \"RamenSoftware.Windhawk\"", StringComparison.Ordinal)));
    }
}
