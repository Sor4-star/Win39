using System;
using System.IO;
using System.Net.Http;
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
            core.Settings.IsStatusBarEnabled = false;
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

    private async Task CaptureFromUriAsync(string uriString)
    {
        try
        {
            Directory.CreateDirectory(DownloadsDirectory);
            StatusText.Text = "Baixando mídia selecionada...";

            byte[] bytes;
            string ext;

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
                    : ".png";
            }
            else
            {
                using var resp = await SharedHttp.GetAsync(uriString);
                resp.EnsureSuccessStatusCode();
                bytes = await resp.Content.ReadAsByteArrayAsync();
                var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                ext = ResolveExtension(uriString, mediaType);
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

    private static string ResolveExtension(string uriString, string contentType)
    {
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

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Win39/1.0");
        return client;
    }
}
