using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.Profiles;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;
using Xunit;

namespace Win39.Tests;

public sealed class ProfileServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public ProfileServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"win39-profile-tests-{Guid.NewGuid():N}");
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

    private (ProfileService Service, InMemoryRegistryAccessor Registry, FakeCommandRunner Runner) CreateService(
        Func<string, string, Action<string>?, CancellationToken, Task<CommandResult>>? commandHandler = null)
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var appDataDir = Path.Combine(_tempRoot, "appdata");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(appDataDir);

        var paths = new AppPaths(baseDir, appDataDir);
        paths.EnsureDirectoriesExist();

        var log = new LogService();
        var registry = new InMemoryRegistryAccessor();
        var runner = new FakeCommandRunner(commandHandler);
        var backupStore = new TweakBackupStore(paths, log);
        var restorePoint = new RestorePointService(runner, log);
        var explorer = new ExplorerService(log);

        var appCatalog = new AppCatalogService();
        var tweakCatalog = new TweakCatalogService();
        var personalization = new NativePersonalizationService(registry, backupStore, explorer, log);
        var winget = new WingetService(runner, log);
        var tweakEngine = new TweakEngineService(tweakCatalog, registry, backupStore, restorePoint, runner, log);

        var service = new ProfileService(appCatalog, tweakCatalog, personalization, winget, tweakEngine, log);
        return (service, registry, runner);
    }

    [Fact]
    public async Task ProfileService_ExportAndImport_RoundTripsAllFields()
    {
        var (service, _, _) = CreateService();
        var filePath = Path.Combine(_tempRoot, "profiles", "gamer-setup.json");
        var createdUtc = new DateTime(2026, 5, 15, 12, 30, 0, DateTimeKind.Utc);

        var original = new ProfileData(
            SchemaVersion: "1.0",
            Name: "Gamer Setup",
            CreatedUtc: createdUtc,
            SkinId: "sakura-miku",
            Language: "pt-BR",
            AppIds: ["Mozilla.Firefox", "Google.Chrome"],
            TweakIds: ["privacy-app-launch-tracking", "privacy-tailored-experiences"],
            PersonalizationStates: new Dictionary<string, bool>
            {
                ["dark-mode-system"] = true,
                ["hide-widgets"] = true,
                ["taskbar-align-left"] = false
            });

        await service.ExportAsync(filePath, original);

        Assert.True(File.Exists(filePath));

        var loadResult = await service.ImportAsync(filePath);

        Assert.True(loadResult.Success);
        Assert.Null(loadResult.ErrorMessage);
        Assert.Empty(loadResult.Warnings);
        Assert.NotNull(loadResult.Profile);

        var loaded = loadResult.Profile!;
        Assert.Equal("1.0", loaded.SchemaVersion);
        Assert.Equal("Gamer Setup", loaded.Name);
        Assert.Equal(createdUtc, loaded.CreatedUtc);
        Assert.Equal("sakura-miku", loaded.SkinId);
        Assert.Equal("pt-BR", loaded.Language);
        Assert.Equal(["Mozilla.Firefox", "Google.Chrome"], loaded.AppIds);
        Assert.Equal(["privacy-app-launch-tracking", "privacy-tailored-experiences"], loaded.TweakIds);
        Assert.Equal(3, loaded.PersonalizationStates.Count);
        Assert.True(loaded.PersonalizationStates["dark-mode-system"]);
        Assert.True(loaded.PersonalizationStates["hide-widgets"]);
        Assert.False(loaded.PersonalizationStates["taskbar-align-left"]);
    }

    [Fact]
    public async Task ProfileService_Import_ReportsWarningsForUnknownIds_AndKeepsValidEntries()
    {
        var (service, _, _) = CreateService();
        var filePath = Path.Combine(_tempRoot, "mixed-profile.json");

        var json = """
        {
          "SchemaVersion": "",
          "Name": "Mixed Profile",
          "CreatedUtc": "2026-05-15T12:00:00Z",
          "SkinId": "classic-miku",
          "Language": "en-US",
          "AppIds": [
            "Mozilla.Firefox",
            "Contoso.CustomWingetApp",
            "   "
          ],
          "TweakIds": [
            "privacy-app-launch-tracking",
            "nonexistent-tweak-id"
          ],
          "PersonalizationStates": {
            "dark-mode-system": true,
            "unknown-personalization-id": true
          }
        }
        """;

        await File.WriteAllTextAsync(filePath, json);

        var result = await service.ImportAsync(filePath);

        Assert.True(result.Success);
        Assert.Null(result.ErrorMessage);
        Assert.NotNull(result.Profile);

        var profile = result.Profile!;
        Assert.Equal("1.0", profile.SchemaVersion);

        // Known curated app and unknown custom Winget app are both kept; whitespace app ID is skipped.
        Assert.Equal(["Mozilla.Firefox", "Contoso.CustomWingetApp"], profile.AppIds);

        // Valid tweak kept, unknown tweak stripped.
        Assert.Equal(["privacy-app-launch-tracking"], profile.TweakIds);

        // Valid personalization kept, unknown personalization stripped.
        Assert.Single(profile.PersonalizationStates);
        Assert.True(profile.PersonalizationStates["dark-mode-system"]);
        Assert.False(profile.PersonalizationStates.ContainsKey("unknown-personalization-id"));

        // Warnings reported for custom app, empty app, unknown tweak, and unknown personalization.
        Assert.Contains(result.Warnings, w => w.Contains("Contoso.CustomWingetApp", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, w => w.Contains("nonexistent-tweak-id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, w => w.Contains("unknown-personalization-id", StringComparison.OrdinalIgnoreCase));
        Assert.True(result.Warnings.Count >= 4);
    }

    [Fact]
    public async Task ProfileService_Import_ReturnsStructuredError_OnCorruptJson()
    {
        var (service, _, _) = CreateService();
        var filePath = Path.Combine(_tempRoot, "corrupt.json");
        await File.WriteAllTextAsync(filePath, "{ not valid json [");

        var result = await service.ImportAsync(filePath);

        Assert.False(result.Success);
        Assert.Null(result.Profile);
        Assert.Empty(result.Warnings);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task ProfileService_Import_ReturnsStructuredError_OnMissingFile_AndNullJson()
    {
        var (service, _, _) = CreateService();

        var missingResult = await service.ImportAsync(Path.Combine(_tempRoot, "does-not-exist.json"));
        Assert.False(missingResult.Success);
        Assert.Null(missingResult.Profile);
        Assert.Empty(missingResult.Warnings);
        Assert.False(string.IsNullOrWhiteSpace(missingResult.ErrorMessage));

        var nullFilePath = Path.Combine(_tempRoot, "null.json");
        await File.WriteAllTextAsync(nullFilePath, "null");

        var nullResult = await service.ImportAsync(nullFilePath);
        Assert.False(nullResult.Success);
        Assert.Null(nullResult.Profile);
        Assert.Empty(nullResult.Warnings);
        Assert.False(string.IsNullOrWhiteSpace(nullResult.ErrorMessage));
    }

    [Fact]
    public async Task ProfileService_ApplyProfileAsync_AppliesAppsTweaksAndPersonalization_AndAggregatesResult()
    {
        var (service, registry, runner) = CreateService();

        var profile = new ProfileData(
            SchemaVersion: "1.0",
            Name: "Full Apply",
            CreatedUtc: DateTime.UtcNow,
            SkinId: "classic-miku",
            Language: "en-US",
            AppIds: ["Mozilla.Firefox"],
            TweakIds: ["privacy-app-launch-tracking"],
            PersonalizationStates: new Dictionary<string, bool>
            {
                ["dark-mode-system"] = true
            });

        var progressReports = new List<BatchProgress>();
        var progress = new SynchronousProgress<BatchProgress>(p => progressReports.Add(p));
        var logs = new List<string>();

        var result = await service.ApplyProfileAsync(
            profile,
            createRestorePoint: false,
            progress: progress,
            onLog: msg => logs.Add(msg));

        Assert.Equal(3, result.Succeeded);
        Assert.Equal(0, result.Failed);
        Assert.Empty(result.FailedItems);
        Assert.NotEmpty(result.Messages);
        Assert.NotEmpty(progressReports);
        Assert.Equal(3, progressReports[^1].Total);
        Assert.Equal(3, progressReports[^1].Completed);

        // Verify winget install was invoked
        Assert.Contains(runner.Invocations, inv =>
            inv.FileName.Equals("winget", StringComparison.OrdinalIgnoreCase) &&
            inv.Arguments.Contains("Mozilla.Firefox", StringComparison.OrdinalIgnoreCase));

        // Verify registry tweak was applied
        var tweakVal = registry.ReadValue("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs");
        Assert.True(tweakVal.Exists);
        Assert.Equal(0, tweakVal.Value);

        // Verify personalization was applied
        var themeVal = registry.ReadValue("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme");
        Assert.True(themeVal.Exists);
        Assert.Equal(0, themeVal.Value);
    }

    [Fact]
    public async Task ProfileService_ApplyProfileAsync_ContinuesOnPartialFailure_AndReportsFailedItems()
    {
        var (service, _, _) = CreateService((fileName, args, _, _) =>
        {
            if (fileName.Equals("winget", StringComparison.OrdinalIgnoreCase) &&
                args.Contains("Bad.Package", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new CommandResult(1, string.Empty, "Package not found"));
            }

            return Task.FromResult(new CommandResult(0, string.Empty, string.Empty));
        });

        var profile = new ProfileData(
            SchemaVersion: "1.0",
            Name: "Partial Failure",
            CreatedUtc: DateTime.UtcNow,
            SkinId: null,
            Language: null,
            AppIds: ["Bad.Package"],
            TweakIds: ["privacy-app-launch-tracking"],
            PersonalizationStates: new Dictionary<string, bool>
            {
                ["unknown-personalization-id"] = true,
                ["dark-mode-system"] = true
            });

        var result = await service.ApplyProfileAsync(profile, createRestorePoint: false);

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(2, result.Failed);
        Assert.Contains("Bad.Package", result.FailedItems);
        Assert.Contains("unknown-personalization-id", result.FailedItems);
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
