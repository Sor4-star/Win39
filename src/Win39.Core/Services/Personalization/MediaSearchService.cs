using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Personalization;

public sealed record MediaSearchResult(
    string Id,
    string Title,
    string Kind, // "Image", "Gif", "Audio", "CursorPack", "AnimatedWallpaper"
    string SourceName,
    string PreviewUrl,
    string DownloadUrl,
    string PageUrl,
    string Subtitle);

public sealed class MediaSearchService
{
    private static readonly HttpClient SharedHttp = CreateHttpClient();

    private readonly AppPaths _paths;
    private readonly ILogService _log;
    private readonly HttpClient _http;

    public MediaSearchService(AppPaths paths, ILogService log, HttpClient? httpClient = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _http = httpClient ?? SharedHttp;
    }

    public string DownloadsDirectory => Path.Combine(_paths.DataRoot, "media-downloads");

    public async Task<IReadOnlyList<MediaSearchResult>> SearchGifsAsync(
        string query,
        string? tenorApiKey = null,
        CancellationToken ct = default)
    {
        var q = query?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(q)) q = "hatsune miku";

        if (!string.IsNullOrWhiteSpace(tenorApiKey))
        {
            var url = $"https://tenor.googleapis.com/v2/search?q={Uri.EscapeDataString(q)}&key={Uri.EscapeDataString(tenorApiKey.Trim())}&limit=20&media_filter=gif,tinygif";
            _log.Info(nameof(MediaSearchService), $"Searching Tenor v2 GIFs for '{q}'...");
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseTenorV2Json(json);
        }

        // Keyless fallback: Openverse GIF search
        var openverseUrl = $"https://api.openverse.org/v1/images/?q={Uri.EscapeDataString(q)}&extension=gif&page_size=20";
        _log.Info(nameof(MediaSearchService), $"Searching Openverse GIFs for '{q}'...");
        using var ovResp = await _http.GetAsync(openverseUrl, ct).ConfigureAwait(false);
        ovResp.EnsureSuccessStatusCode();
        var ovJson = await ovResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseOpenverseImagesJson(ovJson, kind: "Gif");
    }

    public async Task<IReadOnlyList<MediaSearchResult>> SearchImagesAsync(string query, CancellationToken ct = default)
    {
        var q = string.IsNullOrWhiteSpace(query) ? "hatsune miku" : query.Trim();
        var url = $"https://api.openverse.org/v1/images/?q={Uri.EscapeDataString(q)}&page_size=20";
        _log.Info(nameof(MediaSearchService), $"Searching Openverse images for '{q}'...");
        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseOpenverseImagesJson(json, kind: "Image");
    }

    public async Task<IReadOnlyList<MediaSearchResult>> SearchAudioAsync(string query, CancellationToken ct = default)
    {
        var q = string.IsNullOrWhiteSpace(query) ? "notification chime" : query.Trim();
        var url = $"https://api.openverse.org/v1/audio/?q={Uri.EscapeDataString(q)}&page_size=20";
        _log.Info(nameof(MediaSearchService), $"Searching Openverse audio for '{q}'...");
        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseOpenverseAudioJson(json);
    }

    public async Task<IReadOnlyList<MediaSearchResult>> SearchCursorPacksAsync(string query, CancellationToken ct = default)
    {
        var q = string.IsNullOrWhiteSpace(query)
            ? "windows cursor pack cur ani"
            : $"{query.Trim()} windows cursor";
        return await SearchGitHubReposAsync(q, kind: "CursorPack", ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MediaSearchResult>> SearchAnimatedWallpapersAsync(string query, CancellationToken ct = default)
    {
        var q = string.IsNullOrWhiteSpace(query)
            ? "lively wallpaper animated"
            : $"{query.Trim()} lively wallpaper";
        return await SearchGitHubReposAsync(q, kind: "AnimatedWallpaper", ct).ConfigureAwait(false);
    }

    public async Task<string> DownloadMediaAsync(MediaSearchResult item, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrWhiteSpace(item.DownloadUrl))
        {
            throw new InvalidOperationException("No direct download URL available for this item.");
        }

        Directory.CreateDirectory(DownloadsDirectory);
        var uri = new Uri(item.DownloadUrl);
        var ext = Path.GetExtension(uri.AbsolutePath);
        if (string.IsNullOrWhiteSpace(ext) || ext.Length > 5)
        {
            ext = item.Kind switch
            {
                "Gif" => ".gif",
                "Audio" => ".wav",
                _ => ".png"
            };
        }

        var safeId = SanitizeFileName(item.Id);
        var target = Path.Combine(DownloadsDirectory, $"{item.Kind.ToLowerInvariant()}-{safeId}{ext}");
        var bytes = await _http.GetByteArrayAsync(item.DownloadUrl, ct).ConfigureAwait(false);
        await File.WriteAllBytesAsync(target, bytes, ct).ConfigureAwait(false);

        _log.Info(nameof(MediaSearchService), $"Downloaded media '{item.Title}' to {target}.");
        return target;
    }

    public static string BuildExternalSearchUrl(string provider, string query)
    {
        var q = Uri.EscapeDataString(string.IsNullOrWhiteSpace(query) ? "hatsune miku" : query.Trim());
        return provider.Trim().ToLowerInvariant() switch
        {
            "tenor" => $"https://tenor.com/search/{q}-gifs",
            "pinterest" => $"https://www.pinterest.com/search/pins/?q={q}",
            "myinstants" => $"https://www.myinstants.com/en/search/?name={q}",
            "rwdesigner" => $"http://www.rw-designer.com/cursor-search?q={q}",
            "moewalls" => $"https://moewalls.com/?s={q}",
            "mylivewallpapers" => $"https://mylivewallpapers.com/?s={q}",
            _ => $"https://www.google.com/search?q={q}"
        };
    }

    public static IReadOnlyList<MediaSearchResult> ParseTenorV2Json(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var list = new List<MediaSearchResult>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        foreach (var el in results.EnumerateArray())
        {
            var id = GetStr(el, "id") ?? Guid.NewGuid().ToString("N")[..8];
            var title = GetStr(el, "content_description") ?? "Tenor GIF";
            var pageUrl = GetStr(el, "itemurl") ?? "https://tenor.com";

            string? gifUrl = null;
            string? tinyUrl = null;
            if (el.TryGetProperty("media_formats", out var mf) && mf.ValueKind == JsonValueKind.Object)
            {
                if (mf.TryGetProperty("gif", out var g)) gifUrl = GetStr(g, "url");
                if (mf.TryGetProperty("tinygif", out var tg)) tinyUrl = GetStr(tg, "url");
            }

            if (string.IsNullOrWhiteSpace(gifUrl)) continue;
            list.Add(new MediaSearchResult(id, title, "Gif", "Tenor", tinyUrl ?? gifUrl, gifUrl, pageUrl, "Tenor GIF"));
        }

        return list;
    }

    public static IReadOnlyList<MediaSearchResult> ParseOpenverseImagesJson(string json, string kind)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var list = new List<MediaSearchResult>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        foreach (var el in results.EnumerateArray())
        {
            var id = GetStr(el, "id") ?? Guid.NewGuid().ToString("N")[..8];
            var title = GetStr(el, "title") ?? "Untitled";
            var url = GetStr(el, "url");
            if (string.IsNullOrWhiteSpace(url)) continue;

            var thumb = GetStr(el, "thumbnail") ?? url;
            var pageUrl = GetStr(el, "foreign_landing_url") ?? url;
            var creator = GetStr(el, "creator") ?? "Openverse";
            var license = GetStr(el, "license") ?? "CC";
            list.Add(new MediaSearchResult(id, title, kind, "Openverse", thumb, url, pageUrl, $"{creator} · {license.ToUpperInvariant()}"));
        }

        return list;
    }

    public static IReadOnlyList<MediaSearchResult> ParseOpenverseAudioJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var list = new List<MediaSearchResult>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        foreach (var el in results.EnumerateArray())
        {
            var id = GetStr(el, "id") ?? Guid.NewGuid().ToString("N")[..8];
            var title = GetStr(el, "title") ?? "Audio Clip";
            var url = GetStr(el, "url");
            if (string.IsNullOrWhiteSpace(url)) continue;

            var pageUrl = GetStr(el, "foreign_landing_url") ?? url;
            var creator = GetStr(el, "creator") ?? "Openverse";
            var ext = GetStr(el, "filetype") ?? "audio";
            list.Add(new MediaSearchResult(id, title, "Audio", "Openverse Audio", string.Empty, url, pageUrl, $"{creator} · .{ext}"));
        }

        return list;
    }

    public static IReadOnlyList<MediaSearchResult> ParseGitHubReposJson(string json, string kind)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        var list = new List<MediaSearchResult>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return [];

        foreach (var el in items.EnumerateArray())
        {
            var id = el.TryGetProperty("id", out var idEl) ? idEl.ToString() : Guid.NewGuid().ToString("N")[..8];
            var name = GetStr(el, "full_name") ?? GetStr(el, "name") ?? "Repository";
            var htmlUrl = GetStr(el, "html_url") ?? string.Empty;
            var desc = GetStr(el, "description") ?? string.Empty;
            var stars = el.TryGetProperty("stargazers_count", out var st) && st.TryGetInt32(out var n) ? n : 0;
            var avatar = el.TryGetProperty("owner", out var owner) && owner.ValueKind == JsonValueKind.Object
                ? GetStr(owner, "avatar_url") ?? string.Empty
                : string.Empty;

            if (string.IsNullOrWhiteSpace(htmlUrl)) continue;
            list.Add(new MediaSearchResult(id, name, kind, "GitHub", avatar, string.Empty, htmlUrl, $"★ {stars} · {desc}"));
        }

        return list;
    }

    private async Task<IReadOnlyList<MediaSearchResult>> SearchGitHubReposAsync(string query, string kind, CancellationToken ct)
    {
        var url = $"https://api.github.com/search/repositories?q={Uri.EscapeDataString(query)}&sort=stars&per_page=15";
        _log.Info(nameof(MediaSearchService), $"Searching GitHub ({kind}): '{query}'...");
        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseGitHubReposJson(json, kind);
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString() : null;

    private static string SanitizeFileName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = raw.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
        }

        return new string(chars);
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Win39/1.0 (+https://github.com/Sor4-star/Win39)");
        return client;
    }
}
