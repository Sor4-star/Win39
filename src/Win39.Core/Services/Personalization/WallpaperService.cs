using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Personalization;

public sealed record WallpaperItem(
    string Id,
    string Resolution,
    string FullUrl,
    string ThumbUrl,
    string Category,
    long FileSizeBytes);

public sealed class WallpaperService
{
    private const int SpiSetDeskWallpaper = 0x0014;
    private const int SpifUpdateIniFile = 0x01;
    private const int SpifSendChange = 0x02;

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private readonly ILogService _log;
    private readonly HttpClient _http;
    private readonly string _downloadDirectory;

    public WallpaperService(ILogService log, HttpClient? httpClient = null, string? downloadDirectory = null)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _http = httpClient ?? SharedHttpClient;
        _downloadDirectory = string.IsNullOrWhiteSpace(downloadDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Win39 Wallpapers")
            : downloadDirectory;
    }

    public string DownloadDirectory => _downloadDirectory;

    public async Task<IReadOnlyList<WallpaperItem>> SearchWallhavenAsync(
        string query,
        string minResolution = "1920x1080",
        int page = 1,
        CancellationToken ct = default)
    {
        var q = Uri.EscapeDataString(query?.Trim() ?? string.Empty);
        var res = Uri.EscapeDataString(string.IsNullOrWhiteSpace(minResolution) ? "1920x1080" : minResolution);
        var sorting = string.IsNullOrWhiteSpace(query) ? "toplist" : "relevance";
        var url = $"https://wallhaven.cc/api/v1/search?q={q}&purity=100&atleast={res}&sorting={sorting}&page={Math.Max(1, page)}";

        _log.Info(nameof(WallpaperService), $"Searching Wallhaven: '{query}' ({minResolution})...");
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var results = ParseWallhavenJson(json);
        _log.Info(nameof(WallpaperService), $"Found {results.Count} wallpapers.");
        return results;
    }

    public static IReadOnlyList<WallpaperItem> ParseWallhavenJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var list = new List<WallpaperItem>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        foreach (var item in dataEl.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var path = item.TryGetProperty("path", out var pathEl) ? pathEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var resolution = item.TryGetProperty("resolution", out var resEl) ? resEl.GetString() ?? string.Empty : string.Empty;
            var category = item.TryGetProperty("category", out var catEl) ? catEl.GetString() ?? "general" : "general";
            var fileSize = item.TryGetProperty("file_size", out var sizeEl) && sizeEl.TryGetInt64(out var sz) ? sz : 0L;

            var thumb = path;
            if (item.TryGetProperty("thumbs", out var thumbsEl) && thumbsEl.ValueKind == JsonValueKind.Object)
            {
                if (thumbsEl.TryGetProperty("small", out var smallEl) && !string.IsNullOrWhiteSpace(smallEl.GetString()))
                {
                    thumb = smallEl.GetString()!;
                }
                else if (thumbsEl.TryGetProperty("large", out var largeEl) && !string.IsNullOrWhiteSpace(largeEl.GetString()))
                {
                    thumb = largeEl.GetString()!;
                }
            }

            list.Add(new WallpaperItem(id, resolution, path, thumb, category, fileSize));
        }

        return list;
    }

    public async Task<string> DownloadWallpaperAsync(WallpaperItem item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        Directory.CreateDirectory(_downloadDirectory);
        var ext = Path.GetExtension(new Uri(item.FullUrl).AbsolutePath);
        if (string.IsNullOrWhiteSpace(ext))
        {
            ext = ".jpg";
        }

        var targetPath = Path.Combine(_downloadDirectory, $"wallhaven-{item.Id}{ext}");
        _log.Info(nameof(WallpaperService), $"Downloading wallpaper {item.Id} ({item.Resolution})...");

        var bytes = await _http.GetByteArrayAsync(item.FullUrl, ct).ConfigureAwait(false);
        await File.WriteAllBytesAsync(targetPath, bytes, ct).ConfigureAwait(false);

        _log.Info(nameof(WallpaperService), $"Saved wallpaper to {targetPath}.");
        return targetPath;
    }

    public bool ApplyWallpaper(string localFilePath)
    {
        if (!File.Exists(localFilePath))
        {
            throw new FileNotFoundException("Wallpaper file not found.", localFilePath);
        }

        var fullPath = Path.GetFullPath(localFilePath);
        var ok = SystemParametersInfoW(SpiSetDeskWallpaper, 0, fullPath, SpifUpdateIniFile | SpifSendChange);
        if (ok)
        {
            _log.Info(nameof(WallpaperService), $"Applied desktop wallpaper: {fullPath}");
        }
        else
        {
            _log.Warn(nameof(WallpaperService), $"SystemParametersInfoW failed for '{fullPath}'.");
        }

        return ok;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Win39/1.0 (+https://github.com/Win39)");
        return client;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(int uAction, int uParam, string lpvParam, int fuWinIni);
}
