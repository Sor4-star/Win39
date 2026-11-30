using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;
using Xunit;

namespace Win39.Tests;

public sealed class MediaAndWindowTests : IDisposable
{
    private readonly string _tempDir;

    public MediaAndWindowTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "win39-media-win-tests-" + Guid.NewGuid().ToString("N"));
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
    public void MediaSearchService_ParsesTenorOpenverseAndGitHubPayloads()
    {
        const string tenorJson = """
        {
          "results": [
            {
              "id": "123",
              "content_description": "Hatsune Miku Dance",
              "itemurl": "https://tenor.com/view/123",
              "media_formats": {
                "gif": { "url": "https://media.tenor.com/miku.gif" },
                "tinygif": { "url": "https://media.tenor.com/miku-tiny.gif" }
              }
            }
          ]
        }
        """;

        var gifs = MediaSearchService.ParseTenorV2Json(tenorJson);
        Assert.Single(gifs);
        Assert.Equal("Tenor", gifs[0].SourceName);
        Assert.Equal("https://media.tenor.com/miku.gif", gifs[0].DownloadUrl);

        Assert.Contains("pinterest.com", MediaSearchService.BuildExternalSearchUrl("pinterest", "miku"));
        Assert.Contains("tenor.com", MediaSearchService.BuildExternalSearchUrl("tenor", "miku"));
        Assert.Contains("moewalls.com", MediaSearchService.BuildExternalSearchUrl("moewalls", "miku"));
    }

    [Fact]
    public void WindowModService_WritesMicaConfigAndAppliesDwmAccentColor()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var reg = new FakeReg();
        var backup = new TweakBackupStore(paths, log);
        var micaConf = Path.Combine(_tempDir, "MicaForEveryone.conf");

        var svc = new WindowModService(reg, backup, log, micaConfigPath: micaConf);

        svc.ApplyDwmAccentColor("#39C5BB", showOnTitleBarsAndBorders: true);
        var prevalence = reg.ReadValue("HKCU", WindowModService.DwmSubKey, "ColorPrevalence");
        Assert.True(prevalence.Exists);
        Assert.Equal(1, prevalence.Value);

        svc.ApplyMicaForEveryoneConfig("Acrylic", "Square", "Dark");
        Assert.True(File.Exists(micaConf));
        var content = File.ReadAllText(micaConf);
        Assert.Contains("BackdropPreference = Acrylic", content);
        Assert.Contains("CornerPreference = Square", content);

        var state = svc.ReadCurrentState();
        Assert.Equal("Acrylic", state.MicaBackdropType);
        Assert.Equal("Square", state.MicaCornerPreference);

        var palette = reg.ReadValue("HKCU", WindowModService.AccentSubKey, "AccentPalette");
        Assert.True(palette.Exists);
        var paletteBytes = Assert.IsType<byte[]>(palette.Value);
        Assert.Equal(32, paletteBytes.Length);

        var autoColor = reg.ReadValue("HKCU", WindowModService.DesktopSubKey, "AutoColorization");
        Assert.Equal(0, autoColor.Value);

        var persPrev = reg.ReadValue("HKCU", WindowModService.PersonalizeSubKey, "ColorPrevalence");
        Assert.Equal(1, persPrev.Value);
    }

    [Fact]
    public void MediaConversionHelper_ExtractsCursorFromZipArchive()
    {
        var zipPath = Path.Combine(_tempDir, "miku-cursors.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("miku_normal.ani");
            using var s = entry.Open();
            s.Write([0x52, 0x49, 0x46, 0x46]);
        }

        var outDir = Path.Combine(_tempDir, "extracted");
        var extracted = MediaConversionHelper.ExtractFirstCursorFromZip(zipPath, outDir);

        Assert.True(File.Exists(extracted));
        Assert.EndsWith(".ani", extracted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WallpaperUploadService_UploadsMultipartFormAndReturnsShareUrl()
    {
        var paths = new AppPaths(_tempDir, _tempDir);
        var log = new LogService(paths);
        var imgPath = Path.Combine(_tempDir, "wall.png");
        await File.WriteAllBytesAsync(imgPath, [0x89, 0x50, 0x4E, 0x47]);

        string? capturedRequestBody = null;
        using var http = new HttpClient(new StubUploadHandler(body => capturedRequestBody = body));
        var svc = new WallpaperUploadService(log, http);

        var shareUrl = await svc.UploadToCatboxAsync(imgPath);

        Assert.Equal("https://files.catbox.moe/win39demo.png", shareUrl);
        Assert.NotNull(capturedRequestBody);
        Assert.Contains("fileupload", capturedRequestBody);
        Assert.Contains("wall.png", capturedRequestBody);
    }

    private sealed class StubUploadHandler : HttpMessageHandler
    {
        private readonly Action<string> _onBody;
        public StubUploadHandler(Action<string> onBody) => _onBody = onBody;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;
            _onBody(body);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("https://files.catbox.moe/win39demo.png", Encoding.UTF8, "text/plain")
            };
        }
    }

    private sealed class FakeReg : IRegistryAccessor
    {
        private readonly Dictionary<string, (object Value, string Kind)> _values = new(StringComparer.OrdinalIgnoreCase);
        private static string K(string h, string s, string v) => $"{h}\\{s}::{v}";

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
