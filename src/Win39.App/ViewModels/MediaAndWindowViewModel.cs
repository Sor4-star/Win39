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
    private readonly WallpaperService _wallpaperService;
    private readonly AppPaths _paths;
    private readonly ILogService _log;

    public MediaAndWindowViewModel(
        MediaSearchService mediaSearch,
        WindowModService windowMod,
        SystemIconService iconService,
        WallpaperService wallpaperService,
        AppPaths paths,
        ILogService log)
    {
        _mediaSearch = mediaSearch;
        _windowMod = windowMod;
        _iconService = iconService;
        _wallpaperService = wallpaperService;
        _paths = paths;
        _log = log;

        LoadWindowState();
    }

    public AppPaths Paths => _paths;
    public ILogService Log => _log;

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
    private string _lastCapturedMediaPath = string.Empty;

    [ObservableProperty]
    private string _lastCapturedFileName = string.Empty;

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
                "GIFs" => await _mediaSearch.SearchGifsAsync(MediaQuery, null),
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

    public void OnMediaCaptured(string localFilePath)
    {
        LastCapturedMediaPath = localFilePath;
        LastCapturedFileName = Path.GetFileName(localFilePath);
        StatusMessage = $"Captured '{LastCapturedFileName}' in Win39 media folder!";
    }

    [RelayCommand]
    private void SetCapturedAsDesktop()
    {
        if (string.IsNullOrWhiteSpace(LastCapturedMediaPath) || !File.Exists(LastCapturedMediaPath)) return;
        try
        {
            var ok = _wallpaperService.ApplyWallpaper(LastCapturedMediaPath);
            StatusMessage = ok ? $"Applied '{LastCapturedFileName}' as Desktop wallpaper!" : "Could not apply captured file as wallpaper.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void SetCapturedAsStartLogo()
    {
        if (string.IsNullOrWhiteSpace(LastCapturedMediaPath) || !File.Exists(LastCapturedMediaPath)) return;
        try
        {
            var (staged, _) = _iconService.StageStartButtonMedia(LastCapturedMediaPath);
            var applied = _iconService.ApplyStartButtonToWindhawk(staged);
            StatusMessage = applied
                ? $"Applied '{LastCapturedFileName}' as Start Button logo in Windhawk!"
                : $"Staged '{LastCapturedFileName}' for Windhawk Taskbar Styler!";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void OpenCapturedFile()
    {
        if (string.IsNullOrWhiteSpace(LastCapturedMediaPath) || !File.Exists(LastCapturedMediaPath)) return;
        OpenUrl(LastCapturedMediaPath);
    }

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
            var count = _windowMod.ApplyDwmAccentColor(CustomAccentHex, ColorOnTitleBars);
            StatusMessage = $"Applied Windows DWM accent color {CustomAccentHex} (updated {count} open window(s))!";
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
            if (ColorOnTitleBars)
            {
                _windowMod.ApplyDwmAccentColor(CustomAccentHex, true);
            }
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
            var borderHex = ColorOnTitleBars ? CustomAccentHex : null;
            var liveCount = _windowMod.ApplyLiveDwmToAllOpenWindows(SelectedBackdrop, SelectedCorner, SelectedTitleBarColor, borderHex);
            _windowMod.StartLiveDwmEnforcer(SelectedBackdrop, SelectedCorner, SelectedTitleBarColor, borderHex);

            _windowMod.ApplyMicaForEveryoneConfig(SelectedBackdrop, SelectedCorner, SelectedTitleBarColor);
            var restarted = _windowMod.RestartMicaForEveryone();
            IsMicaInstalled = restarted || _windowMod.ReadCurrentState().IsMicaForEveryoneInstalled;
            StatusMessage = $"Applied DWM ({SelectedBackdrop} / {SelectedCorner}) to {liveCount} open window(s)" +
                            (restarted ? " + MicaForEveryone active!" : " (auto-applying to new windows while Win39 runs).");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Window DWM error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void RestoreMicaConfig()
    {
        var count = _windowMod.ResetAllOpenWindowsToDefault();
        var ok = _windowMod.RestoreMicaForEveryoneConfig();
        if (ok)
        {
            _windowMod.RestartMicaForEveryone();
            LoadWindowState();
        }

        StatusMessage = $"Reset DWM corners/backdrop on {count} open window(s)" +
                        (ok ? " and restored MicaForEveryone.conf." : ".");
    }

    [RelayCommand]
    private void OpenMicaApp()
    {
        if (!_windowMod.OpenMicaForEveryoneApp())
        {
            StatusMessage = "MicaForEveryone executable not found — install it first.";
        }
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
