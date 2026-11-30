using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Services.Apps;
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
    public const string LivelyWingetId = "rocksdanister.LivelyWallpaper";
    public const string PersonalizationCspSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\PersonalizationCSP";
    private const int SpiSetDeskWallpaper = 0x0014;
    private const int SpifUpdateIniFile = 0x01;
    private const int SpifSendChange = 0x02;

    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private readonly ILogService _log;
    private readonly IRegistryAccessor? _registry;
    private readonly WingetService? _winget;
    private readonly ICommandRunner? _runner;
    private readonly HttpClient _http;
    private readonly string _downloadDirectory;

    public WallpaperService(
        ILogService log,
        HttpClient? httpClient = null,
        string? downloadDirectory = null,
        IRegistryAccessor? registry = null,
        WingetService? winget = null,
        ICommandRunner? runner = null)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _http = httpClient ?? SharedHttpClient;
        _registry = registry;
        _winget = winget;
        _runner = runner;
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

    public bool ApplyLockScreenWallpaper(string localFilePath)
    {
        if (!File.Exists(localFilePath))
        {
            throw new FileNotFoundException("Lock screen wallpaper file not found.", localFilePath);
        }

        if (_registry is null)
        {
            throw new InvalidOperationException("Registry accessor not configured for Lock Screen wallpaper.");
        }

        var fullPath = Path.GetFullPath(localFilePath);
        _registry.WriteValue("HKLM", PersonalizationCspSubKey, "LockScreenImageStatus", 1, "DWord");
        _registry.WriteValue("HKLM", PersonalizationCspSubKey, "LockScreenImagePath", fullPath, "String");
        _registry.WriteValue("HKLM", PersonalizationCspSubKey, "LockScreenImageUrl", fullPath, "String");
        _log.Info(nameof(WallpaperService), $"Applied Lock Screen wallpaper: {fullPath}");
        return true;
    }

    public void RestoreLockScreenWallpaper()
    {
        if (_registry is null) return;
        _registry.DeleteValue("HKLM", PersonalizationCspSubKey, "LockScreenImageStatus");
        _registry.DeleteValue("HKLM", PersonalizationCspSubKey, "LockScreenImagePath");
        _registry.DeleteValue("HKLM", PersonalizationCspSubKey, "LockScreenImageUrl");
        _log.Info(nameof(WallpaperService), "Restored Windows default Lock Screen wallpaper policy.");
    }

    public bool IsLivelyInstalled() => FindLivelyExecutable() is not null;

    public async Task<bool> InstallLivelyWallpaperAsync(Action<string>? onLog = null, CancellationToken ct = default)
    {
        if (_winget is null) return false;
        _log.Info(nameof(WallpaperService), $"Installing Lively Wallpaper ({LivelyWingetId}) via Winget...");
        var res = await _winget.InstallBatchAsync([LivelyWingetId], onLog: onLog, ct: ct).ConfigureAwait(false);
        return res.Succeeded > 0 && res.Failed == 0;
    }

    public async Task<bool> ApplyAnimatedWallpaperWithLivelyAsync(string mediaFilePath, CancellationToken ct = default)
    {
        if (!File.Exists(mediaFilePath))
        {
            throw new FileNotFoundException("Animated wallpaper file not found.", mediaFilePath);
        }

        var fullPath = Path.GetFullPath(mediaFilePath);
        var livelyExe = FindLivelyExecutable();
        if (livelyExe is null)
        {
            _log.Warn(nameof(WallpaperService), "Lively Wallpaper not found. Install Lively Wallpaper first.");
            return false;
        }

        var livelyDir = Path.GetDirectoryName(livelyExe) ?? string.Empty;
        var cliExe = Path.Combine(livelyDir, "livelycu.exe");
        if (File.Exists(cliExe) && _runner is not null)
        {
            var result = await _runner.RunAsync(cliExe, $"setwp --file \"{fullPath}\"", ct: ct).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                _log.Info(nameof(WallpaperService), $"Applied animated wallpaper via Lively CLI: {fullPath}");
                return true;
            }
        }

        // Fallback: launch Lively with file argument
        Process.Start(new ProcessStartInfo(livelyExe, $"setwp --file \"{fullPath}\"")
        {
            UseShellExecute = true,
            WorkingDirectory = livelyDir
        });
        _log.Info(nameof(WallpaperService), $"Launched Lively Wallpaper with '{fullPath}'.");
        return true;
    }

    private static string? FindLivelyExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Lively Wallpaper", "Lively.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lively Wallpaper", "Lively.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Lively Wallpaper", "Lively.exe")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Win39/1.0 (+https://github.com/Sor4-star/Win39)");
        return client;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoW(int uAction, int uParam, string lpvParam, int fuWinIni);
}
