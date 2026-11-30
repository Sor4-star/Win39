using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Win39.App.Resources;
using Win39.App.Views.Dialogs;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class SystemIconTargetVm : ObservableObject
{
    private readonly LocalizationManager _localization;

    public SystemIconTargetVm(SystemIconTarget target, string currentPath, LocalizationManager localization)
    {
        Target = target;
        _currentIconPath = currentPath;
        _localization = localization;
    }

    public SystemIconTarget Target { get; }
    public string Id => Target.Id;

    public string Name =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Target.NameEn
            : Target.NamePt;

    [ObservableProperty]
    private string _currentIconPath;

    public void NotifyLanguageChanged() => OnPropertyChanged(nameof(Name));
}

public sealed partial class GpuBrandingItemVm : ObservableObject
{
    public GpuBrandingItemVm(GpuBrandingEntry entry)
    {
        SlotKey = entry.SlotKey;
        _displayName = entry.DisplayName;
    }

    public string SlotKey { get; }
    public string SlotLabel => $"GPU [{SlotKey}]";

    [ObservableProperty]
    private string _displayName;
}

public sealed partial class CursorTargetVm : ObservableObject
{
    private readonly LocalizationManager _localization;

    public CursorTargetVm(CursorTarget target, string currentPath, LocalizationManager localization)
    {
        Target = target;
        _currentPath = string.IsNullOrWhiteSpace(currentPath) ? "(Default)" : currentPath;
        _localization = localization;
    }

    public CursorTarget Target { get; }
    public string RegistryValueName => Target.RegistryValueName;

    public string Name =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Target.NameEn
            : Target.NamePt;

    [ObservableProperty]
    private string _currentPath;

    public void NotifyLanguageChanged() => OnPropertyChanged(nameof(Name));
}

public sealed partial class SoundTargetVm : ObservableObject
{
    private readonly LocalizationManager _localization;

    public SoundTargetVm(SoundEventTarget target, string currentPath, LocalizationManager localization)
    {
        Target = target;
        _currentPath = string.IsNullOrWhiteSpace(currentPath) ? "(Muted / Default)" : currentPath;
        _localization = localization;
    }

    public SoundEventTarget Target { get; }
    public string EventKey => Target.EventKey;

    public string Name =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Target.NameEn
            : Target.NamePt;

    [ObservableProperty]
    private string _currentPath;

    public void NotifyLanguageChanged() => OnPropertyChanged(nameof(Name));
}

public sealed partial class AestheticsViewModel : ObservableObject
{
    private readonly SystemIconService _iconService;
    private readonly SystemBrandingService _brandingService;
    private readonly WallpaperService _wallpaperService;
    private readonly CursorAndSoundService _cursorSoundService;
    private readonly ThirdPartyModService _modService;
    private readonly AppPaths _paths;
    private readonly LocalizationManager _localization;
    private readonly ILogService _log;

    public AestheticsViewModel(
        SystemIconService iconService,
        SystemBrandingService brandingService,
        WallpaperService wallpaperService,
        CursorAndSoundService cursorSoundService,
        ThirdPartyModService modService,
        AppPaths paths,
        LocalizationManager localization,
        ILogService log)
    {
        _iconService = iconService;
        _brandingService = brandingService;
        _wallpaperService = wallpaperService;
        _cursorSoundService = cursorSoundService;
        _modService = modService;
        _paths = paths;
        _localization = localization;
        _log = log;

        foreach (var target in _iconService.GetTargets())
        {
            IconTargets.Add(new SystemIconTargetVm(target, _iconService.GetCurrentIconPath(target.Id), _localization));
        }

        foreach (var cursor in _cursorSoundService.GetCursorTargets())
        {
            CursorTargets.Add(new CursorTargetVm(cursor, _cursorSoundService.GetCurrentCursorPath(cursor.RegistryValueName), _localization));
        }

        foreach (var sound in _cursorSoundService.GetSoundTargets())
        {
            SoundTargets.Add(new SoundTargetVm(sound, _cursorSoundService.GetCurrentSoundPath(sound.EventKey), _localization));
        }

        _localization.LanguageChanged += _ =>
        {
            foreach (var t in IconTargets) t.NotifyLanguageChanged();
            foreach (var c in CursorTargets) c.NotifyLanguageChanged();
            foreach (var s in SoundTargets) s.NotifyLanguageChanged();
        };

        IsLivelyInstalled = _wallpaperService.IsLivelyInstalled();
        LoadCurrentBranding();
    }

    public ObservableCollection<SystemIconTargetVm> IconTargets { get; } = [];
    public ObservableCollection<GpuBrandingItemVm> Gpus { get; } = [];
    public ObservableCollection<CursorTargetVm> CursorTargets { get; } = [];
    public ObservableCollection<SoundTargetVm> SoundTargets { get; } = [];
    public ObservableCollection<WallpaperItem> Wallpapers { get; } = [];

    public string[] QuickWallpaperTags { get; } =
    [
        "hatsune miku",
        "sakura miku",
        "anime",
        "cyberpunk",
        "minimalist",
        "dark abstract",
        "nature 4k"
    ];

    public string[] ResolutionOptions { get; } = ["1920x1080", "2560x1440", "3840x2160"];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _startLogoPath = string.Empty;

    [ObservableProperty]
    private string _windhawkStartSnippet = string.Empty;

    [ObservableProperty]
    private string _cpuDisplayName = string.Empty;

    [ObservableProperty]
    private bool _persistCpuNameAtLogon = true;

    [ObservableProperty]
    private string _oemManufacturer = string.Empty;

    [ObservableProperty]
    private string _oemModel = string.Empty;

    [ObservableProperty]
    private string _oemSupportUrl = string.Empty;

    [ObservableProperty]
    private string _oemLogoPath = string.Empty;

    [ObservableProperty]
    private string _wallpaperQuery = "hatsune miku";

    [ObservableProperty]
    private string _selectedResolution = "1920x1080";

    [ObservableProperty]
    private bool _isLivelyInstalled;

    public void LoadCurrentBranding()
    {
        try
        {
            var snap = _brandingService.ReadCurrent();
            CpuDisplayName = snap.CpuName;
            OemManufacturer = snap.OemManufacturer;
            OemModel = snap.OemModel;
            OemSupportUrl = snap.OemSupportUrl;
            OemLogoPath = snap.OemLogoPath;

            Gpus.Clear();
            var gpus = snap.Gpus ?? _brandingService.ReadAllGpus();
            foreach (var gpu in gpus)
            {
                Gpus.Add(new GpuBrandingItemVm(gpu));
            }
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(AestheticsViewModel), $"Could not read current branding: {ex.Message}");
        }
    }

    // === SYSTEM ICONS & START LOGO ===

    [RelayCommand]
    private void PickAndApplyIcon(SystemIconTargetVm? targetVm)
    {
        if (targetVm is null) return;

        var dialog = new OpenFileDialog
        {
            Title = $"Select icon image for {targetVm.Name}",
            Filter = "Icons & Images (*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.ico;*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            ApplyIconFile(targetVm, dialog.FileName);
        }
        catch (Exception ex)
        {
            _log.Error(nameof(AestheticsViewModel), $"Failed to apply icon for '{targetVm.Id}'.", ex);
            StatusMessage = $"Icon error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void BrowseAndApplyIcon(SystemIconTargetVm? targetVm)
    {
        if (targetVm is null) return;
        var path = MediaPickerWindow.PickOnline(_paths, _log, $"Buscar Ícone — {targetVm.Name}", "pinterest", "hatsune miku icon");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            ApplyIconFile(targetVm, path);
        }
        catch (Exception ex)
        {
            _log.Error(nameof(AestheticsViewModel), $"Failed to apply online icon for '{targetVm.Id}'.", ex);
            StatusMessage = $"Icon error: {ex.Message}";
        }
    }

    private void ApplyIconFile(SystemIconTargetVm targetVm, string filePath)
    {
        var storedPath = filePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
            ? _iconService.ApplyIconFromIcoFile(targetVm.Id, filePath)
            : _iconService.ApplyIconFromPngBytes(targetVm.Id, EncodeImageToSquarePng(filePath, 256));

        targetVm.CurrentIconPath = storedPath;
        StatusMessage = $"Updated icon for '{targetVm.Name}'!";
    }

    [RelayCommand]
    private void RestoreIcon(SystemIconTargetVm? targetVm)
    {
        if (targetVm is null) return;
        try
        {
            _iconService.RestoreIcon(targetVm.Id);
            targetVm.CurrentIconPath = _iconService.GetCurrentIconPath(targetVm.Id);
            StatusMessage = $"Restored default icon for '{targetVm.Name}'.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Restore error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void PickStartButtonMedia()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Start Button Image or Animated GIF",
            Filter = "PNG / GIF / JPG (*.png;*.gif;*.jpg;*.jpeg;*.webp)|*.png;*.gif;*.jpg;*.jpeg;*.webp|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var (stored, snippet) = _iconService.StageStartButtonMedia(dialog.FileName);
            StartLogoPath = stored;
            WindhawkStartSnippet = snippet;
            StatusMessage = "Start button image/GIF ready! Click 'Apply directly to Windhawk' or copy the JSON.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Start logo error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void BrowseStartLogoOnline()
    {
        var path = MediaPickerWindow.PickOnline(_paths, _log, "Buscar Logo / GIF (Tenor / Pinterest)", "tenor", "hatsune miku");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var (stored, snippet) = _iconService.StageStartButtonMedia(path);
            StartLogoPath = stored;
            WindhawkStartSnippet = snippet;
            var modInstalled = _iconService.ApplyStartButtonToWindhawk(stored);
            StatusMessage = modInstalled
                ? "Downloaded & applied Start button logo directly to Windhawk!"
                : "Downloaded & staged Start button logo for Windhawk Taskbar Styler!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Start logo error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ApplyStartLogoToWindhawk()
    {
        if (string.IsNullOrWhiteSpace(StartLogoPath) || !File.Exists(StartLogoPath))
        {
            PickStartButtonMedia();
            if (string.IsNullOrWhiteSpace(StartLogoPath)) return;
        }

        try
        {
            var modInstalled = _iconService.ApplyStartButtonToWindhawk(StartLogoPath);
            StatusMessage = modInstalled
                ? "Applied Start button logo directly to Windhawk Taskbar Styler! (Restart Explorer if needed)"
                : "Saved settings for Windhawk Taskbar Styler — install Windhawk + 'Windows 11 Taskbar Styler' to activate.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Windhawk apply error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void RestoreStartLogoInWindhawk()
    {
        try
        {
            _iconService.RestoreStartButtonInWindhawk();
            StatusMessage = "Restored original Start button settings in Windhawk.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void CopyWindhawkSnippet()
    {
        if (string.IsNullOrWhiteSpace(WindhawkStartSnippet)) return;
        Clipboard.SetText(WindhawkStartSnippet);
        StatusMessage = "Windhawk Taskbar Styler JSON copied to clipboard!";
    }

    [RelayCommand]
    private async Task InstallWindhawkAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Installing Windhawk via Winget...";
        try
        {
            var ok = await _modService.InstallAsync("windhawk", line => _log.Info("Windhawk", line));
            StatusMessage = ok
                ? "Windhawk installed! Open it and enable 'Windows 11 Taskbar Styler'."
                : "Windhawk installation failed. Check the log console.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // === COSMETIC HARDWARE BRANDING (CPU + MULTI-GPU + OEM) ===

    [RelayCommand]
    private async Task ApplyCpuNameAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(CpuDisplayName)) return;
        IsBusy = true;
        try
        {
            await _brandingService.SetCpuDisplayNameAsync(CpuDisplayName, PersistCpuNameAtLogon);
            StatusMessage = $"CPU display name set to '{CpuDisplayName}'!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"CPU branding error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreCpuNameAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            await _brandingService.RestoreCpuDisplayNameAsync();
            LoadCurrentBranding();
            StatusMessage = "Original CPU display name restored.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ApplyGpuItemName(GpuBrandingItemVm? gpu)
    {
        if (gpu is null || string.IsNullOrWhiteSpace(gpu.DisplayName)) return;
        try
        {
            _brandingService.SetGpuDisplayName(gpu.SlotKey, gpu.DisplayName);
            StatusMessage = $"GPU [{gpu.SlotKey}] display name set to '{gpu.DisplayName}'!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"GPU branding error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void RestoreGpuItemName(GpuBrandingItemVm? gpu)
    {
        if (gpu is null) return;
        try
        {
            _brandingService.RestoreGpuDisplayName(gpu.SlotKey);
            LoadCurrentBranding();
            StatusMessage = $"Original GPU [{gpu.SlotKey}] display name restored.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void PickOemLogo()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select OEM Logo Image (converted to 120x120 BMP)",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var iconsDir = Path.Combine(_paths.DataRoot, "icons");
            Directory.CreateDirectory(iconsDir);
            var bmpPath = Path.Combine(iconsDir, "oem-logo.bmp");
            SaveImageAsBmp(dialog.FileName, bmpPath, 120);
            OemLogoPath = bmpPath;
            StatusMessage = $"OEM logo prepared at {bmpPath}. Click 'Apply' to save.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Logo conversion error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void BrowseOemLogoOnline()
    {
        var path = MediaPickerWindow.PickOnline(_paths, _log, "Buscar Logo OEM (Pinterest)", "pinterest", "hatsune miku logo");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var iconsDir = Path.Combine(_paths.DataRoot, "icons");
            Directory.CreateDirectory(iconsDir);
            var bmpPath = Path.Combine(iconsDir, "oem-logo.bmp");
            SaveImageAsBmp(path, bmpPath, 120);
            OemLogoPath = bmpPath;
            StatusMessage = $"OEM logo downloaded & prepared at {bmpPath}. Click 'Apply' to save.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Logo conversion error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ApplyOemInfo()
    {
        try
        {
            _brandingService.SetOemInformation(OemManufacturer, OemModel, OemSupportUrl, OemLogoPath);
            StatusMessage = "Windows System > About OEM branding updated!";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void RestoreOemInfo()
    {
        try
        {
            _brandingService.RestoreOemInformation();
            LoadCurrentBranding();
            StatusMessage = "Original OEM information restored.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    // === WALLHAVEN, LOCK SCREEN & LIVELY ANIMATED WALLPAPERS ===

    [RelayCommand]
    public async Task SearchWallpapersAsync(string? overrideQuery = null)
    {
        if (IsBusy) return;
        if (!string.IsNullOrWhiteSpace(overrideQuery))
        {
            WallpaperQuery = overrideQuery;
        }

        IsBusy = true;
        StatusMessage = $"Searching Wallhaven for '{WallpaperQuery}' ({SelectedResolution})...";
        try
        {
            var items = await _wallpaperService.SearchWallhavenAsync(WallpaperQuery, SelectedResolution);
            Wallpapers.Clear();
            foreach (var item in items) Wallpapers.Add(item);
            StatusMessage = $"Found {Wallpapers.Count} wallpapers.";
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(AestheticsViewModel), $"Wallhaven search error: {ex.Message}");
            StatusMessage = $"Wallpaper search error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAndApplyWallpaperAsync(WallpaperItem? item)
    {
        if (item is null || IsBusy) return;
        IsBusy = true;
        StatusMessage = $"Downloading & applying wallpaper {item.Id}...";
        try
        {
            var path = await _wallpaperService.DownloadWallpaperAsync(item);
            var ok = _wallpaperService.ApplyWallpaper(path);
            StatusMessage = ok
                ? $"Desktop wallpaper applied! Saved to {path}"
                : $"Downloaded to {path}, could not apply automatically.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Wallpaper error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DownloadAndApplyLockScreenAsync(WallpaperItem? item)
    {
        if (item is null || IsBusy) return;
        IsBusy = true;
        StatusMessage = $"Downloading & applying Lock Screen {item.Id}...";
        try
        {
            var path = await _wallpaperService.DownloadWallpaperAsync(item);
            _wallpaperService.ApplyLockScreenWallpaper(path);
            StatusMessage = $"Lock Screen wallpaper applied! ({path})";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Lock Screen error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RestoreLockScreen()
    {
        _wallpaperService.RestoreLockScreenWallpaper();
        StatusMessage = "Default Windows Lock Screen restored.";
    }

    [RelayCommand]
    private async Task InstallLivelyAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Installing Lively Wallpaper via Winget...";
        try
        {
            var ok = await _wallpaperService.InstallLivelyWallpaperAsync(line => _log.Info("Lively", line));
            IsLivelyInstalled = _wallpaperService.IsLivelyInstalled();
            StatusMessage = ok
                ? "Lively Wallpaper installed! Now you can pick any MP4/WebM/GIF."
                : "Lively Wallpaper installation failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PickAndApplyAnimatedWallpaperAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Animated Wallpaper (MP4 / WebM / GIF)",
            Filter = "Videos & GIFs (*.mp4;*.webm;*.mkv;*.gif)|*.mp4;*.webm;*.mkv;*.gif|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        IsBusy = true;
        try
        {
            var ok = await _wallpaperService.ApplyAnimatedWallpaperWithLivelyAsync(dialog.FileName);
            IsLivelyInstalled = _wallpaperService.IsLivelyInstalled();
            StatusMessage = ok
                ? $"Animated wallpaper applied via Lively: {Path.GetFileName(dialog.FileName)}"
                : "Install Lively Wallpaper first using the button above.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Animated wallpaper error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task BrowseAnimatedWallpaperOnlineAsync()
    {
        var path = MediaPickerWindow.PickOnline(_paths, _log, "Buscar Wallpaper Animado (MoeWalls)", "moewalls", "hatsune miku");
        if (string.IsNullOrWhiteSpace(path)) return;

        IsBusy = true;
        try
        {
            var ok = await _wallpaperService.ApplyAnimatedWallpaperWithLivelyAsync(path);
            IsLivelyInstalled = _wallpaperService.IsLivelyInstalled();
            StatusMessage = ok
                ? $"Animated wallpaper applied via Lively: {Path.GetFileName(path)}"
                : $"Downloaded to {path}. Install Lively Wallpaper to set it!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Animated wallpaper error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DownloadWallpaperOnlyAsync(WallpaperItem? item)
    {
        if (item is null || IsBusy) return;
        IsBusy = true;
        try
        {
            var path = await _wallpaperService.DownloadWallpaperAsync(item);
            StatusMessage = $"Saved wallpaper to {path}";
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
    private void OpenWallpapersFolder()
    {
        try
        {
            Directory.CreateDirectory(_wallpaperService.DownloadDirectory);
            Process.Start(new ProcessStartInfo(_wallpaperService.DownloadDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    // === CURSORS & SYSTEM SOUNDS ===

    [RelayCommand]
    private void PickCursor(CursorTargetVm? cursor)
    {
        if (cursor is null) return;
        var dialog = new OpenFileDialog
        {
            Title = $"Select cursor (.cur / .ani) for {cursor.Name}",
            Filter = "Windows Cursors (*.cur;*.ani)|*.cur;*.ani|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var path = _cursorSoundService.ApplyCursor(cursor.RegistryValueName, dialog.FileName);
            cursor.CurrentPath = path;
            StatusMessage = $"Applied custom cursor for '{cursor.Name}'!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Cursor error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void BrowseCursorOnline(CursorTargetVm? cursor)
    {
        if (cursor is null) return;
        var picked = MediaPickerWindow.PickOnline(_paths, _log, $"Buscar Cursor — {cursor.Name}", "rwdesigner", "hatsune miku");
        if (string.IsNullOrWhiteSpace(picked)) return;

        try
        {
            var curFile = MediaConversionHelper.ExtractFirstCursorFromZip(picked, _cursorSoundService.CursorsDirectory);
            var applied = _cursorSoundService.ApplyCursor(cursor.RegistryValueName, curFile);
            cursor.CurrentPath = applied;
            StatusMessage = $"Downloaded & applied cursor for '{cursor.Name}'!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Cursor error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void RestoreCursor(CursorTargetVm? cursor)
    {
        if (cursor is null) return;
        _cursorSoundService.RestoreCursor(cursor.RegistryValueName);
        var current = _cursorSoundService.GetCurrentCursorPath(cursor.RegistryValueName);
        cursor.CurrentPath = string.IsNullOrWhiteSpace(current) ? "(Default)" : current;
        StatusMessage = $"Restored default cursor for '{cursor.Name}'.";
    }

    [RelayCommand]
    private void RestoreAllCursors()
    {
        _cursorSoundService.RestoreAllCursors();
        foreach (var c in CursorTargets)
        {
            var current = _cursorSoundService.GetCurrentCursorPath(c.RegistryValueName);
            c.CurrentPath = string.IsNullOrWhiteSpace(current) ? "(Default)" : current;
        }

        StatusMessage = "All system cursors restored to Windows defaults.";
    }

    [RelayCommand]
    private void PickSound(SoundTargetVm? sound)
    {
        if (sound is null) return;
        var dialog = new OpenFileDialog
        {
            Title = $"Select WAV audio for {sound.Name}",
            Filter = "WAV Audio (*.wav)|*.wav"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var path = _cursorSoundService.ApplySound(sound.EventKey, dialog.FileName);
            sound.CurrentPath = path;
            _cursorSoundService.PlayPreviewSound(path);
            StatusMessage = $"Applied custom sound for '{sound.Name}'!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Sound error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void BrowseSoundOnline(SoundTargetVm? sound)
    {
        if (sound is null) return;
        var picked = MediaPickerWindow.PickOnline(_paths, _log, $"Buscar Som — {sound.Name}", "myinstants", "anime notification");
        if (string.IsNullOrWhiteSpace(picked)) return;

        try
        {
            var wavFile = MediaConversionHelper.EnsureWavFile(picked, _cursorSoundService.SoundsDirectory);
            var applied = _cursorSoundService.ApplySound(sound.EventKey, wavFile);
            sound.CurrentPath = applied;
            _cursorSoundService.PlayPreviewSound(applied);
            StatusMessage = $"Downloaded, converted to WAV & applied for '{sound.Name}'!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Sound error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void PreviewSound(SoundTargetVm? sound)
    {
        if (sound is null) return;
        var path = _cursorSoundService.GetCurrentSoundPath(sound.EventKey);
        _cursorSoundService.PlayPreviewSound(path);
    }

    [RelayCommand]
    private void MuteSound(SoundTargetVm? sound)
    {
        if (sound is null) return;
        _cursorSoundService.MuteSound(sound.EventKey);
        sound.CurrentPath = "(Muted)";
        StatusMessage = $"Muted '{sound.Name}'.";
    }

    [RelayCommand]
    private void RestoreSound(SoundTargetVm? sound)
    {
        if (sound is null) return;
        _cursorSoundService.RestoreSound(sound.EventKey);
        var current = _cursorSoundService.GetCurrentSoundPath(sound.EventKey);
        sound.CurrentPath = string.IsNullOrWhiteSpace(current) ? "(Muted / Default)" : current;
        StatusMessage = $"Restored default sound for '{sound.Name}'.";
    }

    private static byte[] EncodeImageToSquarePng(string filePath, int maxSize)
    {
        using var fs = File.OpenRead(filePath);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];

        var scale = Math.Min((double)maxSize / frame.PixelWidth, (double)maxSize / frame.PixelHeight);
        if (scale < 1.0 || frame.PixelWidth > maxSize || frame.PixelHeight > maxSize)
        {
            frame = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static void SaveImageAsBmp(string sourcePath, string outputBmpPath, int maxSize)
    {
        using var fs = File.OpenRead(sourcePath);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];

        var scale = Math.Min((double)maxSize / frame.PixelWidth, (double)maxSize / frame.PixelHeight);
        if (scale < 1.0)
        {
            frame = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
        }

        var encoder = new BmpBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var outFs = File.Create(outputBmpPath);
        encoder.Save(outFs);
    }
}
