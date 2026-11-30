using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Personalization;

public sealed class WallpaperUploadService
{
    public const string CatboxApiUrl = "https://catbox.moe/user/api.php";

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".mp4", ".webm"
    };

    private static readonly HttpClient SharedHttp = CreateHttpClient();

    private readonly ILogService _log;
    private readonly HttpClient _http;

    public WallpaperUploadService(ILogService log, HttpClient? httpClient = null)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _http = httpClient ?? SharedHttp;
    }

    public async Task<string> UploadToCatboxAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Wallpaper file to upload not found.", filePath);
        }

        _log.Info(nameof(WallpaperUploadService), $"Uploading '{Path.GetFileName(filePath)}' to Catbox...");

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("fileupload"), "reqtype");

        await using var fs = File.OpenRead(filePath);
        using var fileContent = new StreamContent(fs);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "fileToUpload", Path.GetFileName(filePath));

        using var resp = await _http.PostAsync(CatboxApiUrl, form, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var url = (await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Unexpected upload response: {url}");
        }

        _log.Info(nameof(WallpaperUploadService), $"Uploaded wallpaper URL: {url}");
        return url;
    }

    public IReadOnlyList<string> ListLocalWallpapers(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory)
            .Where(f => SupportedExtensions.Contains(Path.GetExtension(f)))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Win39/1.0 (+https://github.com/Sor4-star/Win39)");
        return client;
    }
}
