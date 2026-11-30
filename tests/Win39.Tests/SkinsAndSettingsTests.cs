using System;
using System.IO;
using System.Linq;
using Win39.Core.Models;
using Win39.Core.Services.Settings;
using Win39.Core.Services.System;
using Xunit;

namespace Win39.Tests;

public sealed class SkinsAndSettingsTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _baseDir;
    private readonly string _appDataDir;

    public SkinsAndSettingsTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "Win39Tests_" + Guid.NewGuid().ToString("N"));
        _baseDir = Path.Combine(_tempRoot, "base");
        _appDataDir = Path.Combine(_tempRoot, "appdata");
        Directory.CreateDirectory(_baseDir);
        Directory.CreateDirectory(_appDataDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private AppPaths CreateTestPaths()
    {
        var paths = new AppPaths(_baseDir, _appDataDir);
        paths.EnsureDirectoriesExist();
        return paths;
    }

    [Fact]
    public void SkinLoaderService_IncludesThreeBuiltInSkins_WithExactSpecColors()
    {
        var paths = CreateTestPaths();
        var log = new LogService();
        var loader = new SkinLoaderService(paths, log);

        var skins = loader.LoadAllSkins();

        Assert.Equal(3, skins.Count);

        var classic = Assert.Single(skins, s => s.Id == "classic-miku");
        Assert.Equal("Classic Miku", classic.DisplayName);
        Assert.False(classic.IsLightTheme);
        Assert.Equal("#CC0D131A", classic.BackgroundHex);
        Assert.Equal("#B8111B24", classic.SurfaceHex);
        Assert.Equal("#99162430", classic.CardHex);
        Assert.Equal("#5539C5BB", classic.BorderHex);
        Assert.Equal("#39C5BB", classic.AccentPrimaryHex);
        Assert.Equal("#E12885", classic.AccentSecondaryHex);
        Assert.Equal("#F0F8FA", classic.TextPrimaryHex);
        Assert.Equal("#A8C4CC", classic.TextSecondaryHex);
        Assert.True(classic.IsBuiltIn);

        var sakura = Assert.Single(skins, s => s.Id == "sakura-miku");
        Assert.Equal("Sakura Miku", sakura.DisplayName);
        Assert.True(sakura.IsLightTheme);
        Assert.Equal("#D8FFF5F8", sakura.BackgroundHex);
        Assert.Equal("#CCFFEBF2", sakura.SurfaceHex);
        Assert.Equal("#B8FFFFFF", sakura.CardHex);
        Assert.Equal("#66FF6B9D", sakura.BorderHex);
        Assert.Equal("#FF6B9D", sakura.AccentPrimaryHex);
        Assert.Equal("#FFB7C5", sakura.AccentSecondaryHex);
        Assert.Equal("#2D1B24", sakura.TextPrimaryHex);
        Assert.Equal("#6E4B5B", sakura.TextSecondaryHex);
        Assert.True(sakura.IsBuiltIn);

        var snow = Assert.Single(skins, s => s.Id == "snow-miku");
        Assert.Equal("Snow Miku", snow.DisplayName);
        Assert.False(snow.IsLightTheme);
        Assert.Equal("#CC0C1726", snow.BackgroundHex);
        Assert.Equal("#B8122238", snow.SurfaceHex);
        Assert.Equal("#99182D47", snow.CardHex);
        Assert.Equal("#557EC8E3", snow.BorderHex);
        Assert.Equal("#7EC8E3", snow.AccentPrimaryHex);
        Assert.Equal("#E0F7FA", snow.AccentSecondaryHex);
        Assert.Equal("#F0F9FF", snow.TextPrimaryHex);
        Assert.Equal("#A6C8DC", snow.TextSecondaryHex);
        Assert.True(snow.IsBuiltIn);
    }

    [Fact]
    public void SkinLoaderService_LoadsValidCustomSkinJson()
    {
        var paths = CreateTestPaths();
        var log = new LogService();

        var customJson = """
            {
              "Id": "neon-miku",
              "DisplayName": "Neon Miku",
              "IsLightTheme": false,
              "BackgroundHex": "#CC101020",
              "SurfaceHex": "#B8181830",
              "CardHex": "#99202040",
              "BorderHex": "#5500FFCC",
              "AccentPrimaryHex": "#00FFCC",
              "AccentSecondaryHex": "#FF00AA",
              "TextPrimaryHex": "#FFFFFF",
              "TextSecondaryHex": "#B0C4DE"
            }
            """;
        File.WriteAllText(Path.Combine(paths.SkinsDirectory, "neon-miku.json"), customJson);

        var loader = new SkinLoaderService(paths, log);
        var skins = loader.LoadAllSkins();

        Assert.Equal(4, skins.Count);
        var custom = loader.GetByIdOrDefault("neon-miku");
        Assert.Equal("neon-miku", custom.Id);
        Assert.Equal("Neon Miku", custom.DisplayName);
        Assert.False(custom.IsLightTheme);
        Assert.False(custom.IsBuiltIn);
        Assert.Equal("#00FFCC", custom.AccentPrimaryHex);
        Assert.DoesNotContain(log.RecentEntries, e => e.Level == "WARN");
    }

    [Fact]
    public void SkinLoaderService_SkipsCorruptOrInvalidHexSkinJson_AndFallsBackToClassicMiku()
    {
        var paths = CreateTestPaths();
        var log = new LogService();

        // 1. Corrupt malformed JSON
        File.WriteAllText(Path.Combine(paths.SkinsDirectory, "corrupt.json"), "{ not valid json !!!");

        // 2. Valid JSON but invalid hex color
        var invalidHexJson = """
            {
              "Id": "bad-hex",
              "DisplayName": "Bad Hex Skin",
              "IsLightTheme": false,
              "BackgroundHex": "not-a-color",
              "SurfaceHex": "#B8181830",
              "CardHex": "#99202040",
              "BorderHex": "#5500FFCC",
              "AccentPrimaryHex": "#ZZZZZZ",
              "AccentSecondaryHex": "#FF00AA",
              "TextPrimaryHex": "#FFFFFF",
              "TextSecondaryHex": "#B0C4DE"
            }
            """;
        File.WriteAllText(Path.Combine(paths.SkinsDirectory, "bad-hex.json"), invalidHexJson);

        var loader = new SkinLoaderService(paths, log);
        var skins = loader.LoadAllSkins();

        Assert.Equal(3, skins.Count);
        Assert.DoesNotContain(skins, s => s.Id == "bad-hex");

        var warnings = log.RecentEntries.Where(e => e.Level == "WARN").ToList();
        Assert.True(warnings.Count >= 2, $"Expected at least 2 warnings, got {warnings.Count}");

        var fallback = loader.GetByIdOrDefault("bad-hex");
        Assert.Equal("classic-miku", fallback.Id);

        var fallbackNull = loader.GetByIdOrDefault(null);
        Assert.Equal("classic-miku", fallbackNull.Id);
    }

    [Fact]
    public void SettingsService_RoundTripsSettingsJson()
    {
        var paths = CreateTestPaths();
        var log = new LogService();
        var service = new SettingsService(paths, log);

        // Default values when file does not exist yet
        var defaults = service.Load();
        Assert.Equal("classic-miku", defaults.SkinId);
        Assert.Equal("pt-BR", defaults.Language);
        Assert.True(defaults.AutoCreateRestorePoint);
        Assert.True(defaults.AutoRestartExplorer);
        Assert.False(defaults.ShowLogConsole);

        // Save custom settings
        var updated = new AppSettings
        {
            SkinId = "sakura-miku",
            Language = "en-US",
            AutoCreateRestorePoint = false,
            AutoRestartExplorer = false,
            ShowLogConsole = true
        };
        service.Save(updated);

        Assert.True(File.Exists(paths.SettingsFile));

        // Reload and verify round-trip
        var loaded = service.Load();
        Assert.Equal("sakura-miku", loaded.SkinId);
        Assert.Equal("en-US", loaded.Language);
        Assert.False(loaded.AutoCreateRestorePoint);
        Assert.False(loaded.AutoRestartExplorer);
        Assert.True(loaded.ShowLogConsole);
    }
}
