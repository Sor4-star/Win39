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

public sealed partial class AestheticsViewModel : ObservableObject
{
    private readonly SystemIconService _iconService;
    private readonly SystemBrandingService _brandingService;
    private readonly WallpaperService _wallpaperService;
    private readonly ThirdPartyModService _modService;
    private readonly AppPaths _paths;
    private readonly LocalizationManager _localization;
    private readonly ILogService _log;

    public AestheticsViewModel(
        SystemIconService iconService,
        SystemBrandingService brandingService,
        WallpaperService wallpaperService,
        ThirdPartyModService modService,
        AppPaths paths,
        LocalizationManager localization,
        ILogService log)
    {
        _iconService = iconService;
        _brandingService = brandingService;
        _wallpaperService = wallpaperService;
        _modService = modService;
        _paths = paths;
        _localization = localization;
        _log = log;

        foreach (var target in _iconService.GetTargets())
        {
            IconTargets.Add(new SystemIconTargetVm(target, _iconService.GetCurrentIconPath(target.Id), _localization));
        }

        _localization.LanguageChanged += _ =>
        {
            foreach (var t in IconTargets)
            {
                t.NotifyLanguageChanged();
            }
        };

        LoadCurrentBranding();
    }

    public ObservableCollection<SystemIconTargetVm> IconTargets { get; } = [];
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

    // Start Button Logo (PNG/GIF via Windhawk)
    [ObservableProperty]
    private string _startLogoPath = string.Empty;

    [ObservableProperty]
    private string _windhawkStartSnippet = string.Empty;

    // Cosmetic Hardware Branding
    [ObservableProperty]
    private string _cpuDisplayName = string.Empty;

    [ObservableProperty]
    private bool _persistCpuNameAtLogon = true;

    [ObservableProperty]
    private string _gpuDisplayName = string.Empty;

    [ObservableProperty]
    private string _oemManufacturer = string.Empty;

    [ObservableProperty]
    private string _oemModel = string.Empty;

    [ObservableProperty]
    private string _oemSupportUrl = string.Empty;

    [ObservableProperty]
    private string _oemLogoPath = string.Empty;

    // Wallpapers
    [ObservableProperty]
    private string _wallpaperQuery = "hatsune miku";

    [ObservableProperty]
    private string _selectedResolution = "1920x1080";

    public void LoadCurrentBranding()
    {
        try
        {
            var snap = _brandingService.ReadCurrent();
            CpuDisplayName = snap.CpuName;
            GpuDisplayName = snap.GpuName;
            OemManufacturer = snap.OemManufacturer;
            OemModel = snap.OemModel;
            OemSupportUrl = snap.OemSupportUrl;
            OemLogoPath = snap.OemLogoPath;
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(AestheticsViewModel), $"Could not read current branding: {ex.Message}");
        }
    }

    // === SYSTEM ICONS ===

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
            string storedPath;
            if (dialog.FileName.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                storedPath = _iconService.ApplyIconFromIcoFile(targetVm.Id, dialog.FileName);
            }
            else
            {
                var pngBytes = EncodeImageToSquarePng(dialog.FileName, 256);
                storedPath = _iconService.ApplyIconFromPngBytes(targetVm.Id, pngBytes);
            }

            targetVm.CurrentIconPath = storedPath;
            StatusMessage = $"Updated icon for '{targetVm.Name}'! (Restart Explorer if cache doesn't refresh immediately)";
        }
        catch (Exception ex)
        {
            _log.Error(nameof(AestheticsViewModel), $"Failed to apply icon for '{targetVm.Id}'.", ex);
            StatusMessage = $"Icon error: {ex.Message}";
        }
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
            StatusMessage = "Start button image/GIF staged! Copy the Windhawk JSON below into 'Windows 11 Taskbar Styler'.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Start logo error: {ex.Message}";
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
                ? "Windhawk installed! Open it and install 'Windows 11 Taskbar Styler'."
                : "Windhawk installation failed. Check the log console.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // === COSMETIC HARDWARE BRANDING ===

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
            StatusMessage = "Original CPU display name restored (reboot to ensure fresh hardware string).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ApplyGpuName()
    {
        if (string.IsNullOrWhiteSpace(GpuDisplayName)) return;
        try
        {
            _brandingService.SetGpuDisplayName(GpuDisplayName);
            StatusMessage = $"GPU display name set to '{GpuDisplayName}'!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"GPU branding error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void RestoreGpuName()
    {
        try
        {
            _brandingService.RestoreGpuDisplayName();
            LoadCurrentBranding();
            StatusMessage = "Original GPU display name restored.";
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
            StatusMessage = $"OEM logo prepared at {bmpPath}. Click 'Apply OEM' to save.";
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

    // === WALLHAVEN WALLPAPERS ===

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
            foreach (var item in items)
            {
                Wallpapers.Add(item);
            }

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
        StatusMessage = $"Downloading & applying wallpaper {item.Id} ({item.Resolution})...";
        try
        {
            var path = await _wallpaperService.DownloadWallpaperAsync(item);
            var ok = _wallpaperService.ApplyWallpaper(path);
            StatusMessage = ok
                ? $"Wallpaper applied! Saved to {path}"
                : $"Downloaded to {path}, but Windows could not apply it automatically.";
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
    private async Task DownloadWallpaperOnlyAsync(WallpaperItem? item)
    {
        if (item is null || IsBusy) return;
        IsBusy = true;
        StatusMessage = $"Downloading wallpaper {item.Id}...";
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
