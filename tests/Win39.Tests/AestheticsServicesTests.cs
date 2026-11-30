using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;
using Xunit;

namespace Win39.Tests;

public sealed class AestheticsServicesTests : IDisposable
{
    private readonly string _tempDir;

    public AestheticsServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "win39-aesthetics-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SystemIconService_WritesValidIcoHeaderAndRestoresBaseline()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var reg = new InMemoryRegistry();
        var backup = new TweakBackupStore(paths, log);
        var svc = new SystemIconService(paths, reg, backup, log);

        var fakePng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var icoPath = svc.ApplyIconFromPngBytes("this-pc", fakePng);

        Assert.True(File.Exists(icoPath));
        var bytes = File.ReadAllBytes(icoPath);
        Assert.Equal(22 + fakePng.Length, bytes.Length);
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 2)); // ICO type
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 4)); // 1 image

        Assert.Contains("this-pc.ico,0", svc.GetCurrentIconPath("this-pc"));

        svc.RestoreIcon("this-pc");
        Assert.Contains("imageres.dll,-109", svc.GetCurrentIconPath("this-pc"));
    }

    [Fact]
    public async Task SystemBrandingService_AppliesAndRestoresCpuGpuAndOem()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var reg = new InMemoryRegistry();
        reg.WriteValue("HKLM", SystemBrandingService.CpuSubKeyPrefix + "0", "ProcessorNameString", "AMD Ryzen 7 7800X3D", "String");
        reg.WriteValue("HKLM", SystemBrandingService.GpuClassSubKey, "DriverDesc", "NVIDIA GeForce RTX 4070", "String");

        var backup = new TweakBackupStore(paths, log);
        var runner = new FakeRunner();
        var svc = new SystemBrandingService(reg, backup, runner, log);

        await svc.SetCpuDisplayNameAsync("Hatsune Miku 3900X", persistAtLogon: true);
        svc.SetGpuDisplayName("Miku RTX 3939 Ti");
        svc.SetOemInformation("Crypton", "Win39 Rig", "https://win39.local", "");

        var current = svc.ReadCurrent();
        Assert.Equal("Hatsune Miku 3900X", current.CpuName);
        Assert.Equal("Miku RTX 3939 Ti", current.GpuName);
        Assert.Equal("Crypton", current.OemManufacturer);
        Assert.Contains(runner.Calls, c => c.Contains("Win39-CpuBranding", StringComparison.Ordinal));

        await svc.RestoreCpuDisplayNameAsync();
        svc.RestoreGpuDisplayName();
        svc.RestoreOemInformation();

        var restored = svc.ReadCurrent();
        Assert.Equal("AMD Ryzen 7 7800X3D", restored.CpuName);
        Assert.Equal("NVIDIA GeForce RTX 4070", restored.GpuName);
        Assert.Equal(string.Empty, restored.OemManufacturer);
    }

    [Fact]
    public void WallpaperService_ParseWallhavenJson_ExtractsResolutionThumbAndPath()
    {
        const string json = """
        {
          "data": [
            {
              "id": "6l7z67",
              "resolution": "4096x2321",
              "category": "anime",
              "file_size": 2450000,
              "path": "https://w.wallhaven.cc/full/6l/wallhaven-6l7z67.jpg",
              "thumbs": {
                "small": "https://th.wallhaven.cc/small/6l/6l7z67.jpg"
              }
            }
          ]
        }
        """;

        var items = WallpaperService.ParseWallhavenJson(json);

        Assert.Single(items);
        Assert.Equal("6l7z67", items[0].Id);
        Assert.Equal("4096x2321", items[0].Resolution);
        Assert.Equal("https://th.wallhaven.cc/small/6l/6l7z67.jpg", items[0].ThumbUrl);
    }

    [Fact]
    public void SystemBrandingService_EnumeratesAndRenamesMultipleGpusIndependently()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var reg = new InMemoryRegistry();
        reg.AddSubKey("HKLM", SystemBrandingService.GpuClassRootSubKey, "0000");
        reg.AddSubKey("HKLM", SystemBrandingService.GpuClassRootSubKey, "0001");
        reg.WriteValue("HKLM", SystemBrandingService.GpuClassRootSubKey + @"\0000", "DriverDesc", "AMD Radeon Graphics", "String");
        reg.WriteValue("HKLM", SystemBrandingService.GpuClassRootSubKey + @"\0001", "DriverDesc", "NVIDIA GeForce RTX 4080", "String");

        var backup = new TweakBackupStore(paths, log);
        var svc = new SystemBrandingService(reg, backup, new FakeRunner(), log);

        var gpus = svc.ReadAllGpus();
        Assert.Equal(2, gpus.Count);
        Assert.Equal("0000", gpus[0].SlotKey);
        Assert.Equal("0001", gpus[1].SlotKey);

        svc.SetGpuDisplayName("0001", "Miku RTX 3939");
        var updated = svc.ReadAllGpus();
        Assert.Equal("AMD Radeon Graphics", updated[0].DisplayName);
        Assert.Equal("Miku RTX 3939", updated[1].DisplayName);

        svc.RestoreGpuDisplayName("0001");
        Assert.Equal("NVIDIA GeForce RTX 4080", svc.ReadAllGpus()[1].DisplayName);
    }

    [Fact]
    public void CursorAndSoundService_AppliesMutesAndRestoresCursorsAndSounds()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var reg = new InMemoryRegistry();
        reg.WriteValue("HKCU", CursorAndSoundService.CursorsSubKey, "Arrow", @"C:\Windows\Cursors\aero_arrow.cur", "ExpandString");
        reg.WriteValue("HKCU", CursorAndSoundService.SoundsSubKeyPrefix + @"DeviceConnect\.Current", "", @"C:\Windows\Media\Windows Hardware Insert.wav", "String");

        var backup = new TweakBackupStore(paths, log);
        var svc = new CursorAndSoundService(paths, reg, backup, log);

        var fakeCur = Path.Combine(_tempDir, "miku.ani");
        var fakeWav = Path.Combine(_tempDir, "miku.wav");
        File.WriteAllBytes(fakeCur, [1, 2, 3, 4]);
        File.WriteAllBytes(fakeWav, [5, 6, 7, 8]);

        var storedCur = svc.ApplyCursor("Arrow", fakeCur);
        Assert.Equal(storedCur, svc.GetCurrentCursorPath("Arrow"));
        svc.RestoreCursor("Arrow");
        Assert.Equal(@"C:\Windows\Cursors\aero_arrow.cur", svc.GetCurrentCursorPath("Arrow"));

        var storedWav = svc.ApplySound("DeviceConnect", fakeWav);
        Assert.Equal(storedWav, svc.GetCurrentSoundPath("DeviceConnect"));
        svc.MuteSound("DeviceConnect");
        Assert.Equal(string.Empty, svc.GetCurrentSoundPath("DeviceConnect"));
        svc.RestoreSound("DeviceConnect");
        Assert.Equal(@"C:\Windows\Media\Windows Hardware Insert.wav", svc.GetCurrentSoundPath("DeviceConnect"));
    }

    [Fact]
    public void SystemIconService_ApplyAndRestoreStartButtonInWindhawk()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var reg = new InMemoryRegistry();
        var backup = new TweakBackupStore(paths, log);
        var svc = new SystemIconService(paths, reg, backup, log);

        var fakeGif = Path.Combine(_tempDir, "miku.gif");
        File.WriteAllBytes(fakeGif, [0x47, 0x49, 0x46, 0x38]);

        svc.ApplyStartButtonToWindhawk(fakeGif);
        var styleVal = reg.ReadValue("HKLM", SystemIconService.WindhawkTaskbarStylerSettingsSubKey, "controlStyles[1].styles[0]");
        Assert.True(styleVal.Exists);
        Assert.Contains("ImageBrush", styleVal.Value?.ToString() ?? string.Empty);

        svc.RestoreStartButtonInWindhawk();
        Assert.False(reg.ReadValue("HKLM", SystemIconService.WindhawkTaskbarStylerSettingsSubKey, "controlStyles[1].styles[0]").Exists);
    }

    [Fact]
    public async Task SystemBrandingService_PersistAtLogon_UsesScriptFileInsteadOfLongEncodedCommand()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var reg = new InMemoryRegistry();
        reg.WriteValue("HKLM", SystemBrandingService.CpuSubKeyPrefix + "0", "ProcessorNameString", "Stock CPU", "String");
        var backup = new TweakBackupStore(paths, log);
        var runner = new FakeRunner();
        var svc = new SystemBrandingService(reg, backup, runner, log);

        var longCpuName = new string('A', 220) + " Miku Edition";
        await svc.SetCpuDisplayNameAsync(longCpuName, persistAtLogon: true);

        var scriptPath = Path.Combine(paths.ProtectedBackupsDirectory, SystemBrandingService.CpuLogonScriptFileName);
        Assert.True(File.Exists(scriptPath));
        var scriptText = await File.ReadAllTextAsync(scriptPath);
        Assert.Contains(longCpuName, scriptText);

        Assert.Single(runner.Calls);
        Assert.Contains("-File", runner.Calls[0]);
        Assert.DoesNotContain("-EncodedCommand", runner.Calls[0]);

        await svc.RestoreCpuDisplayNameAsync();
        Assert.False(File.Exists(scriptPath));
    }

    [Theory]
    [InlineData("https://tenor.com/search/miku-gifs", true)]
    [InlineData("https://media.tenor.com/abc/miku.gif", true)]
    [InlineData("https://www.pinterest.com/search/pins/?q=miku", true)]
    [InlineData("https://i.pinimg.com/originals/ab/cd/ef.png", true)]
    [InlineData("http://www.rw-designer.com/cursor-search?q=miku", true)]
    [InlineData("https://wallhaven.cc/search?q=miku", true)]
    [InlineData("about:blank", true)]
    [InlineData("https://evil.example.com/phish", false)]
    [InlineData("https://tenor.com.evil.com/fake", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    public void EmbeddedMediaBrowser_IsAllowedNavigationUri_RestrictsToPortalDomains(string uri, bool expected)
    {
        Assert.Equal(expected, Win39.App.Controls.EmbeddedMediaBrowser.IsAllowedNavigationUri(uri));
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public List<string> Calls { get; } = [];
        public Task<CommandResult> RunAsync(string fileName, string arguments, Action<string>? onOutput = null, CancellationToken ct = default)
        {
            Calls.Add($"{fileName} {arguments}");
            return Task.FromResult(new CommandResult(0, string.Empty, string.Empty));
        }
    }

    private sealed class InMemoryRegistry : IRegistryAccessor
    {
        private readonly Dictionary<string, (object Value, string Kind)> _values = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<string>> _subKeys = new(StringComparer.OrdinalIgnoreCase);
        private static string K(string h, string s, string v) => $"{h}\\{s}::{v}";

        public void AddSubKey(string hive, string parent, string child)
        {
            var key = $"{hive}\\{parent}";
            if (!_subKeys.TryGetValue(key, out var list))
            {
                list = [];
                _subKeys[key] = list;
            }

            list.Add(child);
        }

        public IReadOnlyList<string> GetSubKeyNames(string hive, string subKey) =>
            _subKeys.TryGetValue($"{hive}\\{subKey}", out var list) ? list : [];

        public RegistryValueSnapshot ReadValue(string hive, string subKey, string valueName) =>
            _values.TryGetValue(K(hive, subKey, valueName), out var e)
                ? new RegistryValueSnapshot(true, e.Value, e.Kind)
                : new RegistryValueSnapshot(false, null, null);

        public void WriteValue(string hive, string subKey, string valueName, object value, string valueKind) =>
            _values[K(hive, subKey, valueName)] = (value, valueKind);

        public void DeleteValue(string hive, string subKey, string valueName) =>
            _values.Remove(K(hive, subKey, valueName));

        public void DeleteKeyTree(string hive, string subKey) { }
        public bool KeyExists(string hive, string subKey) => false;
        public void CreateKey(string hive, string subKey) { }
    }
}
