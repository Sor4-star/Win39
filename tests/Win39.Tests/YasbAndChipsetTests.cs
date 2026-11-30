using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Drivers;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;
using Xunit;

namespace Win39.Tests;

public sealed class YasbAndChipsetTests : IDisposable
{
    private readonly string _tempDir;

    public YasbAndChipsetTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "win39-yasb-tests-" + Guid.NewGuid().ToString("N"));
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
    public void GpuAdvisorService_AnalyzeChipsetAndPlatform_DetectsAmdIntelAndOem()
    {
        var advisor = new GpuAdvisorService();
        var recs = advisor.AnalyzeChipsetAndPlatform(
            ["AMD Ryzen 7 7800X3D 8-Core Processor", "Intel(R) Core(TM) i7-14700K"],
            motherboardVendor: "ASUSTeK COMPUTER INC.");

        Assert.Contains(recs, r => r.Vendor == "AMD Chipset" && r.OfficialUrl == GpuAdvisorService.AmdChipsetOfficialUrl);
        Assert.Contains(recs, r => r.Vendor == "Intel Chipset" && r.WingetId == GpuAdvisorService.IntelWingetId);
        Assert.Contains(recs, r => r.Vendor == "ASUS");
    }

    [Fact]
    public void YasbService_ParseThemesJson_ParsesValidEntriesAndSortsNewestFirst()
    {
        const string sampleJson = """
        {
          "theme-old": {
            "id": "theme-old",
            "name": "Old Theme",
            "description": "Older",
            "style": "https://example.com/old/styles.css",
            "config": "https://example.com/old/config.yaml",
            "image": "https://example.com/old/image.png",
            "author": "alice",
            "publish_date": "2025-01-01T00:00:00",
            "widgets": ["Clock", "CPU"]
          },
          "theme-new": {
            "id": "theme-new",
            "name": "Miku Bar",
            "description": "Teal glass bar",
            "style": "https://example.com/new/styles.css",
            "config": "https://example.com/new/config.yaml",
            "image": "https://example.com/new/image.png",
            "author": "miku39",
            "publish_date": "2026-11-10T00:00:00",
            "widgets": ["Clock", "Media", "Traffic"]
          }
        }
        """;

        var themes = YasbService.ParseThemesJson(sampleJson);

        Assert.Equal(2, themes.Count);
        Assert.Equal("Miku Bar", themes[0].Name);
        Assert.Equal("miku39", themes[0].Author);
        Assert.Equal(3, themes[0].Widgets.Count);
        Assert.Equal("Old Theme", themes[1].Name);
    }

    [Fact]
    public async Task YasbService_ApplyAndRestoreTheme_PreservesOriginalBackup()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var logger = new LogService(paths);
        var winget = new WingetService(new StubCommandRunner(), logger);
        var yasbDir = Path.Combine(_tempDir, "yasb-config");
        Directory.CreateDirectory(yasbDir);

        await File.WriteAllTextAsync(Path.Combine(yasbDir, "config.yaml"), "original: true");
        await File.WriteAllTextAsync(Path.Combine(yasbDir, "styles.css"), "/* original */");

        using var http = new HttpClient(new StubHttpHandler());
        var svc = new YasbService(winget, logger, http, yasbDir);

        var theme = new YasbThemeItem(
            "miku", "Miku Bar", "Teal", "miku39", "2026-11-10",
            "https://raw.githubusercontent.com/amnweb/yasb-themes/main/themes/miku/styles.css",
            "https://raw.githubusercontent.com/amnweb/yasb-themes/main/themes/miku/config.yaml",
            "https://raw.githubusercontent.com/amnweb/yasb-themes/main/themes/miku/image.png",
            null,
            ["Clock"]);

        await svc.ApplyThemeAsync(theme, restartYasb: false);

        Assert.Equal("theme: miku", await File.ReadAllTextAsync(svc.ConfigYamlPath));
        Assert.Equal("/* miku */", await File.ReadAllTextAsync(svc.StylesCssPath));
        Assert.True(svc.GetStatus().HasWin39Backup);

        var restored = await svc.RestoreBackupAsync(restartYasb: false);
        Assert.True(restored);
        Assert.Equal("original: true", await File.ReadAllTextAsync(svc.ConfigYamlPath));
        Assert.Equal("/* original */", await File.ReadAllTextAsync(svc.StylesCssPath));
    }

    [Theory]
    [InlineData("https://example.com/config.yaml", "https://raw.githubusercontent.com/amnweb/yasb-themes/main/styles.css")]
    [InlineData("http://raw.githubusercontent.com/amnweb/yasb-themes/main/config.yaml", "https://raw.githubusercontent.com/amnweb/yasb-themes/main/styles.css")]
    [InlineData("https://raw.githubusercontent.com/amnweb/yasb-themes/main/../evil/config.yaml", "https://raw.githubusercontent.com/amnweb/yasb-themes/main/styles.css")]
    [InlineData("https://raw.githubusercontent.com/amnweb/yasb-themes/main/config.yaml", "https://evil.org/styles.css")]
    public async Task YasbService_ApplyThemeAsync_RejectsUntrustedUrls(string configUrl, string styleUrl)
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var logger = new LogService(paths);
        var winget = new WingetService(new StubCommandRunner(), logger);
        var yasbDir = Path.Combine(_tempDir, "yasb-untrusted");
        using var http = new HttpClient(new StubHttpHandler());
        var svc = new YasbService(winget, logger, http, yasbDir);

        var theme = new YasbThemeItem(
            "evil", "Evil Theme", "Desc", "attacker", "2026-11-10",
            styleUrl,
            configUrl,
            string.Empty,
            null,
            []);

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ApplyThemeAsync(theme, restartYasb: false));
    }

    private sealed class StubCommandRunner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(string fileName, string arguments, Action<string>? onOutput = null, CancellationToken ct = default) =>
            Task.FromResult(new CommandResult(0, string.Empty, string.Empty));
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri?.AbsoluteUri.EndsWith("config.yaml", StringComparison.OrdinalIgnoreCase) == true
                ? "theme: miku"
                : "/* miku */";

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/plain")
            });
        }
    }
}
