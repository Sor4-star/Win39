using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Personalization;

public sealed class YasbService
{
    public const string YasbWingetId = "AmN.yasb";
    public const string ThemesJsonUrl = "https://raw.githubusercontent.com/amnweb/yasb-themes/main/themes.json";
    public const string YasbGitHubUrl = "https://github.com/amnweb/yasb";

    private static readonly HttpClient SharedHttpClient = CreateDefaultHttpClient();

    private readonly WingetService _winget;
    private readonly ILogService _log;
    private readonly HttpClient _http;
    private readonly string _configDirectory;

    public YasbService(
        WingetService winget,
        ILogService log,
        HttpClient? httpClient = null,
        string? configDirectory = null)
    {
        _winget = winget ?? throw new ArgumentNullException(nameof(winget));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _http = httpClient ?? SharedHttpClient;
        _configDirectory = string.IsNullOrWhiteSpace(configDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "yasb")
            : configDirectory;
    }

    public string ConfigDirectory => _configDirectory;
    public string BackupDirectory => Path.Combine(_configDirectory, "backup-win39");
    public string ConfigYamlPath => Path.Combine(_configDirectory, "config.yaml");
    public string StylesCssPath => Path.Combine(_configDirectory, "styles.css");

    public YasbStatus GetStatus()
    {
        var exePath = FindYasbExecutable();
        var isRunning = false;
        try
        {
            var procs = Process.GetProcessesByName("yasb");
            try
            {
                isRunning = procs.Length > 0;
            }
            finally
            {
                foreach (var p in procs) p.Dispose();
            }
        }
        catch
        {
            isRunning = false;
        }

        var hasConfig = File.Exists(ConfigYamlPath) || File.Exists(StylesCssPath);
        var hasBackup = File.Exists(Path.Combine(BackupDirectory, "config.yaml")) ||
                        File.Exists(Path.Combine(BackupDirectory, "styles.css"));

        return new YasbStatus(
            IsInstalled: exePath is not null,
            IsRunning: isRunning,
            ExecutablePath: exePath,
            ConfigDirectory: _configDirectory,
            HasConfigFiles: hasConfig,
            HasWin39Backup: hasBackup);
    }

    public async Task<bool> InstallYasbAsync(Action<string>? onLog = null, CancellationToken ct = default)
    {
        _log.Info(nameof(YasbService), $"Installing YASB ({YasbWingetId}) via Winget...");
        var result = await _winget.InstallBatchAsync([YasbWingetId], onLog: onLog, ct: ct).ConfigureAwait(false);
        return result.Succeeded > 0 && result.Failed == 0;
    }

    public Task<bool> UninstallYasbAsync(Action<string>? onLog = null, CancellationToken ct = default)
    {
        _log.Info(nameof(YasbService), $"Uninstalling YASB ({YasbWingetId}) via Winget...");
        return _winget.UninstallAsync(YasbWingetId, onLog: onLog, ct: ct);
    }

    public async Task<IReadOnlyList<YasbThemeItem>> FetchThemesAsync(CancellationToken ct = default)
    {
        _log.Info(nameof(YasbService), $"Fetching YASB themes catalog from {ThemesJsonUrl}...");
        using var response = await _http.GetAsync(ThemesJsonUrl, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var themes = ParseThemesJson(json);
        _log.Info(nameof(YasbService), $"Loaded {themes.Count} YASB themes.");
        return themes;
    }

    public static IReadOnlyList<YasbThemeItem> ParseThemesJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var list = new List<YasbThemeItem>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            var el = prop.Value;
            if (el.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = GetString(el, "id") ?? prop.Name;
            var name = GetString(el, "name");
            var style = GetString(el, "style");
            var config = GetString(el, "config");

            if (string.IsNullOrWhiteSpace(name) ||
                string.IsNullOrWhiteSpace(style) ||
                string.IsNullOrWhiteSpace(config))
            {
                continue;
            }

            var description = GetString(el, "description") ?? string.Empty;
            var author = GetString(el, "author") ?? "community";
            var publishDate = GetString(el, "publish_date") ?? string.Empty;
            var image = GetString(el, "image") ?? string.Empty;
            var readme = GetString(el, "readme");

            var widgets = new List<string>();
            if (el.TryGetProperty("widgets", out var widgetsEl) && widgetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var w in widgetsEl.EnumerateArray())
                {
                    if (w.ValueKind == JsonValueKind.String)
                    {
                        var val = w.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            widgets.Add(val);
                        }
                    }
                }
            }

            list.Add(new YasbThemeItem(
                Id: id,
                Name: name,
                Description: description,
                Author: author,
                PublishDate: publishDate,
                StyleUrl: style,
                ConfigUrl: config,
                ImageUrl: image,
                ReadmeUrl: readme,
                Widgets: widgets));
        }

        return list
            .OrderByDescending(t => t.PublishDate, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<bool> ApplyThemeAsync(YasbThemeItem theme, bool restartYasb = true, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(theme);

        if (!IsAllowedThemeUrl(theme.ConfigUrl))
        {
            throw new InvalidOperationException($"Blocked untrusted YASB config URL: '{theme.ConfigUrl}'.");
        }

        if (!IsAllowedThemeUrl(theme.StyleUrl))
        {
            throw new InvalidOperationException($"Blocked untrusted YASB style URL: '{theme.StyleUrl}'.");
        }

        Directory.CreateDirectory(_configDirectory);
        BackupCurrentConfigIfNeeded();

        _log.Info(nameof(YasbService), $"Downloading YASB theme '{theme.Name}' by {theme.Author}...");
        var configContent = await _http.GetStringAsync(theme.ConfigUrl, ct).ConfigureAwait(false);
        var styleContent = await _http.GetStringAsync(theme.StyleUrl, ct).ConfigureAwait(false);

        await File.WriteAllTextAsync(ConfigYamlPath, configContent, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(StylesCssPath, styleContent, ct).ConfigureAwait(false);

        _log.Info(nameof(YasbService), $"Applied YASB theme '{theme.Name}' to {_configDirectory}.");

        if (restartYasb)
        {
            await RestartYasbAsync(ct).ConfigureAwait(false);
        }

        return true;
    }

    public static bool IsAllowedThemeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (url.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(uri.Host, "raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.StartsWith("/amnweb/yasb-themes/", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<bool> RestoreBackupAsync(bool restartYasb = true, CancellationToken ct = default)
    {
        var backupConfig = Path.Combine(BackupDirectory, "config.yaml");
        var backupStyles = Path.Combine(BackupDirectory, "styles.css");

        if (!File.Exists(backupConfig) && !File.Exists(backupStyles))
        {
            _log.Warn(nameof(YasbService), "No Win39 YASB backup found to restore.");
            return false;
        }

        Directory.CreateDirectory(_configDirectory);
        if (File.Exists(backupConfig))
        {
            File.Copy(backupConfig, ConfigYamlPath, overwrite: true);
        }

        if (File.Exists(backupStyles))
        {
            File.Copy(backupStyles, StylesCssPath, overwrite: true);
        }

        _log.Info(nameof(YasbService), "Restored YASB config.yaml and styles.css from Win39 backup.");

        if (restartYasb)
        {
            await RestartYasbAsync(ct).ConfigureAwait(false);
        }

        return true;
    }

    public async Task<bool> RestartYasbAsync(CancellationToken ct = default)
    {
        try
        {
            var procs = Process.GetProcessesByName("yasb");
            try
            {
                foreach (var p in procs)
                {
                    try
                    {
                        p.Kill(entireProcessTree: true);
                        await p.WaitForExitAsync(ct).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore already-exited processes.
                    }
                }
            }
            finally
            {
                foreach (var p in procs) p.Dispose();
            }

            var exe = FindYasbExecutable();
            if (exe is null)
            {
                _log.Warn(nameof(YasbService), "YASB executable not found; install YASB first to launch it.");
                return false;
            }

            var startInfo = new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add(exe);
            Process.Start(startInfo);

            _log.Info(nameof(YasbService), $"Launched YASB unelevated via explorer.exe ({exe}).");
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(YasbService), $"Could not restart YASB: {ex.Message}");
            return false;
        }
    }

    private void BackupCurrentConfigIfNeeded()
    {
        if (!File.Exists(ConfigYamlPath) && !File.Exists(StylesCssPath))
        {
            return;
        }

        Directory.CreateDirectory(BackupDirectory);
        var backupConfig = Path.Combine(BackupDirectory, "config.yaml");
        var backupStyles = Path.Combine(BackupDirectory, "styles.css");

        // Preserve original pre-Win39 files if no backup exists yet.
        if (File.Exists(ConfigYamlPath) && !File.Exists(backupConfig))
        {
            File.Copy(ConfigYamlPath, backupConfig, overwrite: false);
        }

        if (File.Exists(StylesCssPath) && !File.Exists(backupStyles))
        {
            File.Copy(StylesCssPath, backupStyles, overwrite: false);
        }
    }

    private static string? FindYasbExecutable()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "YASB", "yasb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "YASB", "yasb.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "YASB", "yasb.exe")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir.Trim(), "yasb.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string? GetString(JsonElement el, string propName) =>
        el.TryGetProperty(propName, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Win39/1.0 (+https://github.com/Sor4-star/Win39)");
        return client;
    }
}
