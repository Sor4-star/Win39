using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Win39.Core.Services.System;

namespace Win39.App.Controls;

public partial class EmbeddedMediaBrowser : UserControl
{
    private static readonly HttpClient SharedHttp = CreateHttpClient();

    private static readonly string[] AllowedPortalDomains =
    [
        "tenor.com",
        "pinterest.com",
        "pinimg.com",
        "giphy.com",
        "rw-designer.com",
        "myinstants.com",
        "moewalls.com",
        "wallhaven.cc"
    ];

    private AppPaths? _paths;
    private ILogService? _log;
    private string _activePortal = "tenor";
    private bool _initialized;
    private bool _initializing;
    private string? _pendingUrl;

    public EmbeddedMediaBrowser()
    {
        InitializeComponent();
    }

    public event Action<string>? MediaCaptured;

    public string DownloadsDirectory =>
        Path.Combine((_paths ??= AppPaths.CreateDefault()).DataRoot, "media-downloads");

    public void Configure(AppPaths paths, ILogService log, string initialPortal = "tenor", string initialQuery = "hatsune miku")
    {
        _paths = paths;
        _log = log;
        _activePortal = initialPortal;
        QueryBox.Text = initialQuery;
        _pendingUrl = BuildPortalUrl(initialPortal, initialQuery);

        if (_initialized && BrowserView.CoreWebView2 is not null)
        {
            BrowserView.CoreWebView2.Navigate(_pendingUrl);
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized || _initializing) return;
        _initializing = true;

        try
        {
            _paths ??= AppPaths.CreateDefault();
            var userDataDir = Path.Combine(_paths.DataRoot, "webview2-cache");
            Directory.CreateDirectory(userDataDir);
            Directory.CreateDirectory(DownloadsDirectory);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await BrowserView.EnsureCoreWebView2Async(env);

            var core = BrowserView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.NavigationStarting += OnNavigationStarting;
            core.NewWindowRequested += OnNewWindowRequested;
            core.ContextMenuRequested += OnContextMenuRequested;
            core.DownloadStarting += OnDownloadStarting;

            _initialized = true;
            var startUrl = _pendingUrl ?? BuildPortalUrl(_activePortal, QueryBox.Text);
            core.Navigate(startUrl);
        }
        catch (Exception ex)
        {
            _log?.Warn(nameof(EmbeddedMediaBrowser), $"WebView2 init error: {ex.Message}");
            BrowserView.Visibility = Visibility.Collapsed;
            FallbackText.Visibility = Visibility.Visible;
            FallbackText.Text = $"WebView2 Runtime unavailable or blocked: {ex.Message}\nInstall Microsoft Edge WebView2 Runtime to browse Tenor, Pinterest, and cursor portals inline.";
        }
        finally
        {
            _initializing = false;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // Keep CoreWebView2 alive across tab switches inside PersonalizationPage; disposed when window closes if needed.
    }

    public void DisposeBrowser()
    {
        try
        {
            if (BrowserView.CoreWebView2 is not null)
            {
                BrowserView.CoreWebView2.NavigationStarting -= OnNavigationStarting;
                BrowserView.CoreWebView2.NewWindowRequested -= OnNewWindowRequested;
                BrowserView.CoreWebView2.ContextMenuRequested -= OnContextMenuRequested;
                BrowserView.CoreWebView2.DownloadStarting -= OnDownloadStarting;
            }

            BrowserView.Dispose();
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    public static bool IsAllowedNavigationUri(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return false;
        }

        if (string.Equals(uri, "about:blank", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!Uri.TryCreate(uri.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        var isHttpOrHttps = string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if (!isHttpOrHttps || string.IsNullOrWhiteSpace(parsed.Host))
        {
            return false;
        }

        foreach (var domain in AllowedPortalDomains)
        {
            if (string.Equals(parsed.Host, domain, StringComparison.OrdinalIgnoreCase) ||
                parsed.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (IsAllowedNavigationUri(e.Uri))
        {
            return;
        }

        e.Cancel = true;
        StatusText.Text = "Navegação bloqueada: domínio fora da lista permitida.";
        _log?.Warn(nameof(EmbeddedMediaBrowser), $"Blocked WebView2 navigation to disallowed URI: '{e.Uri}'.");
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (IsAllowedNavigationUri(e.Uri) && BrowserView.CoreWebView2 is not null)
        {
            BrowserView.CoreWebView2.Navigate(e.Uri);
        }
        else
        {
            _log?.Warn(nameof(EmbeddedMediaBrowser), $"Blocked WebView2 popup to '{e.Uri}'.");
        }
    }

    private void OnContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (BrowserView.CoreWebView2 is null) return;

        var uri = e.ContextMenuTarget.HasSourceUri
            ? e.ContextMenuTarget.SourceUri
            : e.ContextMenuTarget.HasLinkUri
                ? e.ContextMenuTarget.LinkUri
                : null;

        if (string.IsNullOrWhiteSpace(uri))
        {
            return;
        }

        var item = BrowserView.CoreWebView2.Environment.CreateContextMenuItem(
            "✨ Usar / Baixar no Win39",
            null,
            CoreWebView2ContextMenuItemKind.Command);

        item.CustomItemSelected += async (_, _) =>
        {
            await CaptureFromUriAsync(uri);
        };

        e.MenuItems.Insert(0, item);
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        Directory.CreateDirectory(DownloadsDirectory);
        var fileName = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = $"win39-dl-{DateTime.UtcNow:yyyyMMddHHmmss}.bin";
        }

        var targetPath = Path.Combine(DownloadsDirectory, fileName);
        e.ResultFilePath = targetPath;
        e.Handled = true; // Suppress Edge download popup inside Win39

        StatusText.Text = $"Baixando {fileName}...";

        e.DownloadOperation.StateChanged += (op, _) =>
        {
            if (op is CoreWebView2DownloadOperation dl && dl.State == CoreWebView2DownloadState.Completed)
            {
                Dispatcher.Invoke(() =>
                {
                    StatusText.Text = $"Capturado: {Path.GetFileName(dl.ResultFilePath)}";
                    _log?.Info(nameof(EmbeddedMediaBrowser), $"Captured download: {dl.ResultFilePath}");
                    MediaCaptured?.Invoke(dl.ResultFilePath);
                });
            }
        };
    }

    private static readonly Regex PinterestThumbRegex = new(
        @"^https?://i\.pinimg\.com/(?:236x|474x|564x|736x|1200x)/(.+?)\.(?:jpg|jpeg|png|webp)(?:\?.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private async Task CaptureFromUriAsync(string uriString)
    {
        try
        {
            Directory.CreateDirectory(DownloadsDirectory);
            StatusText.Text = "Baixando mídia selecionada...";

            byte[]? bytes = null;
            string ext = ".png";

            if (uriString.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var commaIdx = uriString.IndexOf(',');
                if (commaIdx < 0) return;
                var header = uriString[5..commaIdx];
                var base64 = uriString[(commaIdx + 1)..];
                bytes = Convert.FromBase64String(base64);
                ext = header.Contains("gif", StringComparison.OrdinalIgnoreCase) ? ".gif"
                    : header.Contains("jpeg", StringComparison.OrdinalIgnoreCase) ? ".jpg"
                    : header.Contains("webp", StringComparison.OrdinalIgnoreCase) ? ".webp"
                    : DetectExtensionFromBytes(bytes, ".png");
            }
            else
            {
                foreach (var candidateUri in BuildCandidateMediaUris(uriString))
                {
                    try
                    {
                        using var resp = await SharedHttp.GetAsync(candidateUri);
                        if (!resp.IsSuccessStatusCode)
                            continue;

                        var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                        if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) ||
                            mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var downloaded = await resp.Content.ReadAsByteArrayAsync();
                        if (downloaded.Length == 0 || LooksLikeHtmlPayload(downloaded))
                            continue;

                        bytes = downloaded;
                        ext = ResolveExtension(candidateUri, mediaType, downloaded);
                        break;
                    }
                    catch
                    {
                        // Try next candidate URI.
                    }
                }
            }

            if (bytes is null || bytes.Length == 0)
            {
                StatusText.Text = "Erro ao capturar: o link selecionado retornou página HTML ou mídia indisponível.";
                _log?.Warn(nameof(EmbeddedMediaBrowser), $"Rejected non-media or HTML payload for '{uriString}'.");
                return;
            }

            var targetPath = Path.Combine(DownloadsDirectory, $"win39-web-{DateTime.UtcNow:yyyyMMddHHmmssfff}{ext}");
            await File.WriteAllBytesAsync(targetPath, bytes);

            StatusText.Text = $"Capturado: {Path.GetFileName(targetPath)}";
            _log?.Info(nameof(EmbeddedMediaBrowser), $"Captured right-click media: {targetPath}");
            MediaCaptured?.Invoke(targetPath);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Erro ao capturar: {ex.Message}";
            _log?.Warn(nameof(EmbeddedMediaBrowser), $"Failed to capture '{uriString}': {ex.Message}");
        }
    }

    private static IReadOnlyList<string> BuildCandidateMediaUris(string uriString)
    {
        var match = PinterestThumbRegex.Match(uriString.Trim());
        if (!match.Success)
            return [uriString];

        var pathBody = match.Groups[1].Value;
        return
        [
            $"https://i.pinimg.com/originals/{pathBody}.png",
            $"https://i.pinimg.com/originals/{pathBody}.jpg",
            uriString
        ];
    }

    private static bool LooksLikeHtmlPayload(byte[] bytes)
    {
        int i = 0;
        while (i < bytes.Length && i < 64 && (bytes[i] == ' ' || bytes[i] == '\t' || bytes[i] == '\r' || bytes[i] == '\n'))
            i++;

        if (i >= bytes.Length || bytes[i] != (byte)'<')
            return false;

        var prefixLen = Math.Min(bytes.Length - i, 32);
        var head = System.Text.Encoding.ASCII.GetString(bytes, i, prefixLen);
        return head.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<head", StringComparison.OrdinalIgnoreCase)
            || head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase);
    }

    private void OnPortalClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string portal)
        {
            _activePortal = portal;
            NavigateToActivePortal();
        }
    }

    private void OnSearchClick(object sender, RoutedEventArgs e) => NavigateToActivePortal();

    private void OnQueryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            NavigateToActivePortal();
        }
    }

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_initialized && BrowserView.CanGoBack) BrowserView.GoBack();
    }

    private void OnForwardClick(object sender, RoutedEventArgs e)
    {
        if (_initialized && BrowserView.CanGoForward) BrowserView.GoForward();
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        if (_initialized) BrowserView.Reload();
    }

    private void NavigateToActivePortal()
    {
        var url = BuildPortalUrl(_activePortal, QueryBox.Text);
        _pendingUrl = url;
        if (_initialized && BrowserView.CoreWebView2 is not null)
        {
            BrowserView.CoreWebView2.Navigate(url);
        }
    }

    public static string BuildPortalUrl(string portal, string? query)
    {
        var raw = string.IsNullOrWhiteSpace(query) ? "hatsune miku" : query.Trim();
        var q = Uri.EscapeDataString(raw);
        return portal.Trim().ToLowerInvariant() switch
        {
            "tenor" => $"https://tenor.com/search/{q}-gifs",
            "pinterest" => $"https://www.pinterest.com/search/pins/?q={q}",
            "giphy" => $"https://giphy.com/search/{q}",
            "rwdesigner" => $"http://www.rw-designer.com/cursor-search?q={q}",
            "myinstants" => $"https://www.myinstants.com/pt/search/?name={q}",
            "moewalls" => $"https://moewalls.com/?s={q}",
            "wallhaven" => $"https://wallhaven.cc/search?q={q}&purity=100",
            _ => $"https://tenor.com/search/{q}-gifs"
        };
    }

    private static string ResolveExtension(string uriString, string contentType, byte[]? bytes = null)
    {
        if (bytes is { Length: >= 4 })
        {
            var magicExt = DetectExtensionFromBytes(bytes, string.Empty);
            if (!string.IsNullOrEmpty(magicExt))
                return magicExt;
        }

        if (contentType.Contains("gif", StringComparison.OrdinalIgnoreCase)) return ".gif";
        if (contentType.Contains("png", StringComparison.OrdinalIgnoreCase)) return ".png";
        if (contentType.Contains("jpeg", StringComparison.OrdinalIgnoreCase)) return ".jpg";
        if (contentType.Contains("webp", StringComparison.OrdinalIgnoreCase)) return ".webp";
        if (contentType.Contains("mpeg", StringComparison.OrdinalIgnoreCase)) return ".mp3";
        if (contentType.Contains("wav", StringComparison.OrdinalIgnoreCase)) return ".wav";
        if (contentType.Contains("mp4", StringComparison.OrdinalIgnoreCase)) return ".mp4";
        if (contentType.Contains("zip", StringComparison.OrdinalIgnoreCase)) return ".zip";

        try
        {
            var ext = Path.GetExtension(new Uri(uriString).AbsolutePath);
            if (!string.IsNullOrWhiteSpace(ext) && ext.Length <= 5) return ext;
        }
        catch
        {
            // Ignore malformed URI paths.
        }

        return ".png";
    }

    private static string DetectExtensionFromBytes(byte[] bytes, string fallback)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return ".png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return ".jpg";
        if (bytes.Length >= 6 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38)
            return ".gif";
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
            return ".webp";
        return fallback;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Win39/1.0");
        return client;
    }
}
