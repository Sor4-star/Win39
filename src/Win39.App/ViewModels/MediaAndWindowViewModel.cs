using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class MediaAndWindowViewModel : ObservableObject
{
    private readonly MediaSearchService _mediaSearch;
    private readonly WindowModService _windowMod;
    private readonly SystemIconService _iconService;
    private readonly ILogService _log;

    public MediaAndWindowViewModel(
        MediaSearchService mediaSearch,
        WindowModService windowMod,
        SystemIconService iconService,
        ILogService log)
    {
        _mediaSearch = mediaSearch;
        _windowMod = windowMod;
        _iconService = iconService;
        _log = log;

        LoadWindowState();
    }

    public ObservableCollection<MediaSearchResult> MediaResults { get; } = [];

    public string[] MediaCategories { get; } = ["GIFs", "Images", "Audio", "Cursors", "Animated Wallpapers"];
    public string[] BackdropOptions { get; } = ["Acrylic", "Mica", "Tabbed", "None", "Default"];
    public string[] CornerOptions { get; } = ["Rounded", "Square", "RoundedSmall", "Default"];
    public string[] TitleBarColorOptions { get; } = ["Dark", "Light", "System", "Default"];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    // Media Hub
    [ObservableProperty]
    private string _selectedMediaCategory = "GIFs";

    [ObservableProperty]
    private string _mediaQuery = "hatsune miku";

    [ObservableProperty]
    private string _tenorApiKey = string.Empty;

    // Window Mods
    [ObservableProperty]
    private bool _colorOnTitleBars;

    [ObservableProperty]
    private bool _nativeTransparency = true;

    [ObservableProperty]
    private bool _disableAeroShake;

    [ObservableProperty]
    private bool _snapLayoutsEnabled = true;

    [ObservableProperty]
    private string _customAccentHex = "#39C5BB";

    [ObservableProperty]
    private string _selectedBackdrop = "Acrylic";

    [ObservableProperty]
    private string _selectedCorner = "Rounded";

    [ObservableProperty]
    private string _selectedTitleBarColor = "Dark";

    [ObservableProperty]
    private bool _isMicaInstalled;

    public void LoadWindowState()
    {
        var st = _windowMod.ReadCurrentState();
        ColorOnTitleBars = st.ColorOnTitleBars;
        NativeTransparency = st.NativeTransparency;
        DisableAeroShake = st.DisableAeroShake;
        SnapLayoutsEnabled = st.SnapLayoutsEnabled;
        SelectedBackdrop = st.MicaBackdropType;
        SelectedCorner = st.MicaCornerPreference;
        SelectedTitleBarColor = st.MicaTitleBarColor;
        IsMicaInstalled = st.IsMicaForEveryoneInstalled;
    }

    // === MEDIA HUB ===

    [RelayCommand]
    private async Task SearchMediaAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = $"Searching {SelectedMediaCategory} for '{MediaQuery}'...";
        try
        {
            var results = SelectedMediaCategory switch
            {
                "GIFs" => await _mediaSearch.SearchGifsAsync(MediaQuery, TenorApiKey),
                "Images" => await _mediaSearch.SearchImagesAsync(MediaQuery),
                "Audio" => await _mediaSearch.SearchAudioAsync(MediaQuery),
                "Cursors" => await _mediaSearch.SearchCursorPacksAsync(MediaQuery),
                "Animated Wallpapers" => await _mediaSearch.SearchAnimatedWallpapersAsync(MediaQuery),
                _ => await _mediaSearch.SearchImagesAsync(MediaQuery)
            };

            MediaResults.Clear();
            foreach (var r in results) MediaResults.Add(r);
            StatusMessage = $"Found {MediaResults.Count} results for '{MediaQuery}' ({SelectedMediaCategory}).";
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(MediaAndWindowViewModel), $"Media search error: {ex.Message}");
            StatusMessage = $"Search error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DownloadMediaItemAsync(MediaSearchResult? item)
    {
        if (item is null || IsBusy) return;

        if (string.IsNullOrWhiteSpace(item.DownloadUrl))
        {
            OpenUrl(item.PageUrl);
            return;
        }

        IsBusy = true;
        StatusMessage = $"Downloading '{item.Title}'...";
        try
        {
            var path = await _mediaSearch.DownloadMediaAsync(item);
            StatusMessage = $"Saved to {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Download error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UseMediaAsStartLogoAsync(MediaSearchResult? item)
    {
        if (item is null || IsBusy || string.IsNullOrWhiteSpace(item.DownloadUrl)) return;
        IsBusy = true;
        StatusMessage = $"Downloading '{item.Title}' and applying as Start Button logo...";
        try
        {
            var path = await _mediaSearch.DownloadMediaAsync(item);
            var (staged, _) = _iconService.StageStartButtonMedia(path);
            var applied = _iconService.ApplyStartButtonToWindhawk(staged);
            StatusMessage = applied
                ? $"Applied '{item.Title}' as Start Button logo in Windhawk!"
                : $"Staged '{item.Title}' for Windhawk Taskbar Styler (install Windhawk to activate).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Start logo error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenExternalSearch(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider)) return;
        var url = MediaSearchService.BuildExternalSearchUrl(provider, MediaQuery);
        OpenUrl(url);
    }

    [RelayCommand]
    private void OpenMediaPage(string? url) => OpenUrl(url);

    [RelayCommand]
    private void OpenDownloadsFolder()
    {
        try
        {
            Directory.CreateDirectory(_mediaSearch.DownloadsDirectory);
            Process.Start(new ProcessStartInfo(_mediaSearch.DownloadsDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    // === WINDOW MODS & DWM ===

    [RelayCommand]
    private void ApplyPresetAccent(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return;
        CustomAccentHex = hex;
        ApplyCustomAccent();
    }

    [RelayCommand]
    private void ApplyCustomAccent()
    {
        try
        {
            _windowMod.ApplyDwmAccentColor(CustomAccentHex, ColorOnTitleBars);
            StatusMessage = $"Applied Windows DWM accent color {CustomAccentHex}!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Accent error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ApplyNativeWindowSettings()
    {
        try
        {
            _windowMod.ApplyNativeWindowSettings(ColorOnTitleBars, NativeTransparency, DisableAeroShake, SnapLayoutsEnabled);
            StatusMessage = "Applied Windows 11 DWM & Window settings!";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void ApplyMicaConfig()
    {
        try
        {
            _windowMod.ApplyMicaForEveryoneConfig(SelectedBackdrop, SelectedCorner, SelectedTitleBarColor);
            var restarted = _windowMod.RestartMicaForEveryone();
            IsMicaInstalled = restarted || _windowMod.ReadCurrentState().IsMicaForEveryoneInstalled;
            StatusMessage = restarted
                ? $"Applied MicaForEveryone ({SelectedBackdrop} / {SelectedCorner}) and restarted!"
                : $"Saved MicaForEveryone.conf ({SelectedBackdrop} / {SelectedCorner}) — install MicaForEveryone to activate.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"MicaForEveryone error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void RestoreMicaConfig()
    {
        var ok = _windowMod.RestoreMicaForEveryoneConfig();
        if (ok)
        {
            _windowMod.RestartMicaForEveryone();
            LoadWindowState();
        }

        StatusMessage = ok
            ? "Restored original MicaForEveryone.conf."
            : "No MicaForEveryone backup found.";
    }

    [RelayCommand]
    private async Task InstallMicaForEveryoneAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Installing MicaForEveryone via Winget...";
        try
        {
            var ok = await _windowMod.InstallMicaForEveryoneAsync(line => _log.Info("MicaForEveryone", line));
            LoadWindowState();
            StatusMessage = ok
                ? "MicaForEveryone installed! Click 'Apply Backdrop & Corners' to activate."
                : "MicaForEveryone installation failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }
}
