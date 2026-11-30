using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed record LocalWallpaperEntry(string FilePath, string FileName, bool IsImage);

public sealed partial class WallpaperStudioViewModel : ObservableObject
{
    private readonly WallpaperService _wallpaperService;
    private readonly WallpaperUploadService _uploadService;
    private readonly ILogService _log;

    public WallpaperStudioViewModel(
        WallpaperService wallpaperService,
        WallpaperUploadService uploadService,
        ILogService log)
    {
        _wallpaperService = wallpaperService;
        _uploadService = uploadService;
        _log = log;

        RefreshLocalLibrary();
        RegeneratePreview();
    }

    public ObservableCollection<LocalWallpaperEntry> LocalWallpapers { get; } = [];

    public string[] ResolutionOptions { get; } = ["1920x1080", "2560x1440", "3840x2160"];
    public string[] StudioThemePresets { get; } =
    [
        "Classic Miku",
        "Sakura Miku",
        "Snow Miku",
        "Cyber Neon",
        "Midnight Dark"
    ];

    [ObservableProperty]
    private string _selectedResolution = "1920x1080";

    [ObservableProperty]
    private string _selectedThemePreset = "Classic Miku";

    [ObservableProperty]
    private string _primaryColorHex = "#0B151E";

    [ObservableProperty]
    private string _secondaryColorHex = "#39C5BB";

    [ObservableProperty]
    private string _backgroundImagePath = string.Empty;

    [ObservableProperty]
    private double _backgroundDimOpacity = 0.30;

    [ObservableProperty]
    private double _backgroundBlurRadius = 6;

    [ObservableProperty]
    private string _overlayImagePath = string.Empty;

    [ObservableProperty]
    private double _overlayScale = 0.80;

    [ObservableProperty]
    private double _overlayHorizontalOffset = 0;

    [ObservableProperty]
    private bool _showCyberGrid = true;

    [ObservableProperty]
    private string _overlayTitleText = "WIN39 // 39";

    [ObservableProperty]
    private double _titleFontSize = 68;

    [ObservableProperty]
    private ImageSource? _previewBitmap;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _uploadedShareUrl = string.Empty;

    partial void OnSelectedThemePresetChanged(string value)
    {
        (PrimaryColorHex, SecondaryColorHex) = value switch
        {
            "Sakura Miku" => ("#2B1321", "#FF6B9D"),
            "Snow Miku" => ("#0A1628", "#7EC8E3"),
            "Cyber Neon" => ("#09061A", "#D946EF"),
            "Midnight Dark" => ("#070B10", "#1E293B"),
            _ => ("#0B151E", "#39C5BB")
        };
        RegeneratePreview();
    }

    partial void OnPrimaryColorHexChanged(string value) => RegeneratePreview();
    partial void OnSecondaryColorHexChanged(string value) => RegeneratePreview();
    partial void OnBackgroundImagePathChanged(string value) => RegeneratePreview();
    partial void OnBackgroundDimOpacityChanged(double value) => RegeneratePreview();
    partial void OnBackgroundBlurRadiusChanged(double value) => RegeneratePreview();
    partial void OnOverlayImagePathChanged(string value) => RegeneratePreview();
    partial void OnOverlayScaleChanged(double value) => RegeneratePreview();
    partial void OnOverlayHorizontalOffsetChanged(double value) => RegeneratePreview();
    partial void OnShowCyberGridChanged(bool value) => RegeneratePreview();
    partial void OnOverlayTitleTextChanged(string value) => RegeneratePreview();
    partial void OnTitleFontSizeChanged(double value) => RegeneratePreview();

    [RelayCommand]
    private void PickBackgroundImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Background Image for Wallpaper Studio",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp"
        };
        if (dialog.ShowDialog() == true)
        {
            BackgroundImagePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void ClearBackgroundImage() => BackgroundImagePath = string.Empty;

    [RelayCommand]
    private void PickOverlayImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Foreground Character / Sticker PNG",
            Filter = "Images (*.png;*.webp;*.jpg;*.jpeg)|*.png;*.webp;*.jpg;*.jpeg"
        };
        if (dialog.ShowDialog() == true)
        {
            OverlayImagePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void ClearOverlayImage() => OverlayImagePath = string.Empty;

    [RelayCommand]
    private void ExportOnly()
    {
        var path = ExportStudioPng();
        if (path is not null)
        {
            StatusMessage = $"Wallpaper created and saved to {path}!";
        }
    }

    [RelayCommand]
    private void ExportAndApplyDesktop()
    {
        var path = ExportStudioPng();
        if (path is null) return;

        var ok = _wallpaperService.ApplyWallpaper(path);
        StatusMessage = ok
            ? $"Created & applied Desktop wallpaper! ({Path.GetFileName(path)})"
            : $"Saved to {path}, could not apply automatically.";
    }

    [RelayCommand]
    private void ExportAndApplyLockScreen()
    {
        var path = ExportStudioPng();
        if (path is null) return;

        _wallpaperService.ApplyLockScreenWallpaper(path);
        StatusMessage = $"Created & applied Lock Screen wallpaper! ({Path.GetFileName(path)})";
    }

    [RelayCommand]
    public void RefreshLocalLibrary()
    {
        LocalWallpapers.Clear();
        foreach (var file in _uploadService.ListLocalWallpapers(_wallpaperService.DownloadDirectory))
        {
            var ext = Path.GetExtension(file);
            var isImg = !string.Equals(ext, ".mp4", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(ext, ".webm", StringComparison.OrdinalIgnoreCase);
            LocalWallpapers.Add(new LocalWallpaperEntry(file, Path.GetFileName(file), isImg));
        }
    }

    [RelayCommand]
    private void ImportLocalWallpaper()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import Wallpaper into Win39 Library",
            Filter = "Wallpapers (*.png;*.jpg;*.jpeg;*.webp;*.gif;*.mp4)|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.mp4"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            Directory.CreateDirectory(_wallpaperService.DownloadDirectory);
            var dest = Path.Combine(_wallpaperService.DownloadDirectory, Path.GetFileName(dialog.FileName));
            if (!string.Equals(Path.GetFullPath(dialog.FileName), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(dialog.FileName, dest, overwrite: true);
            }

            RefreshLocalLibrary();
            StatusMessage = $"Imported '{Path.GetFileName(dest)}' into Win39 Wallpapers library!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Import error: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ApplySavedDesktop(LocalWallpaperEntry? entry)
    {
        if (entry is null) return;
        try
        {
            var ok = _wallpaperService.ApplyWallpaper(entry.FilePath);
            StatusMessage = ok ? $"Applied '{entry.FileName}' as Desktop wallpaper!" : "Could not set wallpaper.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void ApplySavedLockScreen(LocalWallpaperEntry? entry)
    {
        if (entry is null) return;
        try
        {
            _wallpaperService.ApplyLockScreenWallpaper(entry.FilePath);
            StatusMessage = $"Applied '{entry.FileName}' as Lock Screen wallpaper!";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task UploadWallpaperAsync(LocalWallpaperEntry? entry)
    {
        if (entry is null || IsBusy) return;
        IsBusy = true;
        StatusMessage = $"Uploading '{entry.FileName}' to Catbox...";
        try
        {
            var url = await _uploadService.UploadToCatboxAsync(entry.FilePath);
            UploadedShareUrl = url;
            Clipboard.SetText(url);
            StatusMessage = $"Uploaded! Link copied to clipboard: {url}";
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(WallpaperStudioViewModel), $"Upload error: {ex.Message}");
            StatusMessage = $"Upload error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportAndUploadStudioAsync()
    {
        var path = ExportStudioPng();
        if (path is null) return;
        await UploadWallpaperAsync(new LocalWallpaperEntry(path, Path.GetFileName(path), true));
    }

    [RelayCommand]
    private void CopyShareUrl()
    {
        if (string.IsNullOrWhiteSpace(UploadedShareUrl)) return;
        Clipboard.SetText(UploadedShareUrl);
        StatusMessage = "Share URL copied to clipboard!";
    }

    [RelayCommand]
    private void OpenExternalUploadSite(string? url)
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

    private string? ExportStudioPng()
    {
        try
        {
            var (w, h) = ParseResolution(SelectedResolution);
            var rtb = RenderComposition(w, h);
            Directory.CreateDirectory(_wallpaperService.DownloadDirectory);
            var outPath = Path.Combine(_wallpaperService.DownloadDirectory, $"win39-studio-{DateTime.Now:yyyyMMdd-HHmmss}.png");

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(outPath))
            {
                encoder.Save(fs);
            }

            RefreshLocalLibrary();
            _log.Info(nameof(WallpaperStudioViewModel), $"Exported studio wallpaper {w}x{h} to {outPath}.");
            return outPath;
        }
        catch (Exception ex)
        {
            _log.Error(nameof(WallpaperStudioViewModel), "Failed to export studio wallpaper.", ex);
            StatusMessage = $"Studio export error: {ex.Message}";
            return null;
        }
    }

    private void RegeneratePreview()
    {
        try
        {
            var rtb = RenderComposition(640, 360);
            rtb.Freeze();
            PreviewBitmap = rtb;
        }
        catch
        {
            // Ignore transient invalid hex inputs while typing.
        }
    }

    private RenderTargetBitmap RenderComposition(int width, int height)
    {
        var scaleFactor = width / 1920.0;
        var primary = ParseColorOrFallback(PrimaryColorHex, Color.FromRgb(11, 21, 30));
        var secondary = ParseColorOrFallback(SecondaryColorHex, Color.FromRgb(57, 197, 187));

        var visual = new DrawingVisual();
        if (BackgroundBlurRadius > 0 && !string.IsNullOrWhiteSpace(BackgroundImagePath))
        {
            // Apply blur on an inner background visual so foreground overlay & text stay crisp
            var rootGrid = new System.Windows.Controls.Grid { Width = width, Height = height };
            rootGrid.Background = new LinearGradientBrush(primary, secondary, 35);

            var bgImg = LoadBitmap(BackgroundImagePath);
            if (bgImg is not null)
            {
                var imgCtrl = new System.Windows.Controls.Image
                {
                    Source = bgImg,
                    Stretch = Stretch.UniformToFill,
                    Effect = new BlurEffect { Radius = BackgroundBlurRadius * scaleFactor }
                };
                rootGrid.Children.Add(imgCtrl);

                if (BackgroundDimOpacity > 0)
                {
                    rootGrid.Children.Add(new System.Windows.Shapes.Rectangle
                    {
                        Fill = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(BackgroundDimOpacity, 0, 0.9) * 255), 0, 0, 0))
                    });
                }
            }

            rootGrid.Measure(new Size(width, height));
            rootGrid.Arrange(new Rect(0, 0, width, height));
            var bgRtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bgRtb.Render(rootGrid);

            using var dc = visual.RenderOpen();
            dc.DrawImage(bgRtb, new Rect(0, 0, width, height));
            DrawForegroundLayers(dc, width, height, scaleFactor, secondary);
        }
        else
        {
            using var dc = visual.RenderOpen();
            var grad = new LinearGradientBrush(primary, secondary, 35);
            dc.DrawRectangle(grad, null, new Rect(0, 0, width, height));

            var bgImg = LoadBitmap(BackgroundImagePath);
            if (bgImg is not null)
            {
                DrawCoverImage(dc, bgImg, width, height);
                if (BackgroundDimOpacity > 0)
                {
                    dc.DrawRectangle(
                        new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(BackgroundDimOpacity, 0, 0.9) * 255), 0, 0, 0)),
                        null,
                        new Rect(0, 0, width, height));
                }
            }

            DrawForegroundLayers(dc, width, height, scaleFactor, secondary);
        }

        var finalRtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        finalRtb.Render(visual);
        return finalRtb;
    }

    private void DrawForegroundLayers(DrawingContext dc, int width, int height, double scaleFactor, Color accent)
    {
        if (ShowCyberGrid)
        {
            var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(40, accent.R, accent.G, accent.B)), Math.Max(1.0, 1.2 * scaleFactor));
            var step = Math.Max(24.0, 64.0 * scaleFactor);
            for (double x = 0; x < width; x += step) dc.DrawLine(gridPen, new Point(x, 0), new Point(x, height));
            for (double y = 0; y < height; y += step) dc.DrawLine(gridPen, new Point(0, y), new Point(width, y));
        }

        var overlay = LoadBitmap(OverlayImagePath);
        if (overlay is not null)
        {
            var targetH = height * Math.Clamp(OverlayScale, 0.15, 2.0);
            var aspect = (double)overlay.PixelWidth / Math.Max(1, overlay.PixelHeight);
            var targetW = targetH * aspect;
            var x = ((width - targetW) / 2.0) + (OverlayHorizontalOffset * scaleFactor);
            var y = height - targetH;
            dc.DrawImage(overlay, new Rect(x, y, targetW, targetH));
        }

        if (!string.IsNullOrWhiteSpace(OverlayTitleText))
        {
            var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var fontSize = Math.Max(12, TitleFontSize * scaleFactor);

            var glowFt = new FormattedText(
                OverlayTitleText,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                new SolidColorBrush(Color.FromArgb(140, accent.R, accent.G, accent.B)),
                1.0);

            var mainFt = new FormattedText(
                OverlayTitleText,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                Brushes.White,
                1.0);

            var tx = (width - mainFt.Width) / 2.0;
            var ty = height * 0.80 - (mainFt.Height / 2.0);
            dc.DrawText(glowFt, new Point(tx + (3 * scaleFactor), ty + (3 * scaleFactor)));
            dc.DrawText(mainFt, new Point(tx, ty));
        }
    }

    private static void DrawCoverImage(DrawingContext dc, BitmapSource img, int targetW, int targetH)
    {
        var scale = Math.Max((double)targetW / img.PixelWidth, (double)targetH / img.PixelHeight);
        var drawW = img.PixelWidth * scale;
        var drawH = img.PixelHeight * scale;
        var x = (targetW - drawW) / 2.0;
        var y = (targetH - drawH) / 2.0;
        dc.DrawImage(img, new Rect(x, y, drawW, drawH));
    }

    private static BitmapImage? LoadBitmap(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(Path.GetFullPath(path));
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static (int W, int H) ParseResolution(string res) => res switch
    {
        "2560x1440" => (2560, 1440),
        "3840x2160" => (3840, 2160),
        _ => (1920, 1080)
    };

    private static Color ParseColorOrFallback(string hex, Color fallback)
    {
        return WindowModService.TryParseRgbHex(hex, out var r, out var g, out var b)
            ? Color.FromRgb(r, g, b)
            : fallback;
    }
}
