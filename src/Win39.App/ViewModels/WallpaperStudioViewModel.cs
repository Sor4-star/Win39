using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Win39.App.Views.Dialogs;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed record LocalWallpaperEntry(string FilePath, string FileName, bool IsImage);

public enum StudioLayerKind
{
    Image,
    Text,
    Shape,
    Decoration
}

public sealed partial class StudioLayerVm : ObservableObject
{
    private BitmapSource? _cachedProcessedImage;
    private string? _cachedSourcePath;
    private string? _cachedBgRemovalMode;
    private int _cachedBgRemovalTolerance;

    internal Action? OnLayerModified { get; set; }

    public Guid Id { get; init; } = Guid.NewGuid();

    [ObservableProperty]
    private StudioLayerKind _kind;

    [ObservableProperty]
    private string _name = "Camada";

    [ObservableProperty]
    private bool _isVisible = true;

    [ObservableProperty]
    private double _opacity = 1.0;

    [ObservableProperty]
    private double _scale = 1.0;

    [ObservableProperty]
    private double _rotationDegrees;

    [ObservableProperty]
    private double _normalizedX = 0.5;

    [ObservableProperty]
    private double _normalizedY = 0.5;

    [ObservableProperty]
    private string _primaryColorHex = "#FFFFFF";

    [ObservableProperty]
    private string _secondaryColorHex = "#39C5BB";

    [ObservableProperty]
    private double _glowIntensity;

    // Image layer properties
    [ObservableProperty]
    private string _imagePath = string.Empty;

    [ObservableProperty]
    private bool _flipHorizontal;

    [ObservableProperty]
    private string _bgRemovalMode = ColorMath.ChromaModeNone;

    [ObservableProperty]
    private int _bgRemovalTolerance = 36;

    // Text layer properties
    [ObservableProperty]
    private string _textContent = "WIN39 // 39";

    [ObservableProperty]
    private string _fontFamilyName = "Segoe UI";

    [ObservableProperty]
    private double _fontSize = 68;

    [ObservableProperty]
    private bool _isBold = true;

    [ObservableProperty]
    private bool _isItalic;

    [ObservableProperty]
    private double _strokeThickness;

    // Shape layer properties
    [ObservableProperty]
    private string _shapeType = "RoundedRect";

    [ObservableProperty]
    private double _shapeWidthRatio = 0.28;

    [ObservableProperty]
    private double _shapeHeightRatio = 0.28;

    [ObservableProperty]
    private double _fillOpacity = 0.45;

    [ObservableProperty]
    private double _cornerRadius = 24;

    // Decoration layer properties
    [ObservableProperty]
    private string _decorationType = "CyberGrid";

    public bool IsImageLayer => Kind == StudioLayerKind.Image;
    public bool IsTextLayer => Kind == StudioLayerKind.Text;
    public bool IsShapeLayer => Kind == StudioLayerKind.Shape;
    public bool IsDecorationLayer => Kind == StudioLayerKind.Decoration;
    public bool UsesPrimaryColor => Kind != StudioLayerKind.Image;
    public bool UsesSecondaryColor => Kind != StudioLayerKind.Image || GlowIntensity > 0.01;
    public bool UsesChromaKeyTolerance => IsImageLayer && !string.Equals(BgRemovalMode, ColorMath.ChromaModeNone, StringComparison.OrdinalIgnoreCase);

    public string KindBadge => Kind switch
    {
        StudioLayerKind.Image => "PNG",
        StudioLayerKind.Text => "TXT",
        StudioLayerKind.Shape => "FRM",
        StudioLayerKind.Decoration => "DEC",
        _ => "LYR"
    };

    public string VisibilityGlyph => IsVisible ? "●" : "○";

    public string? LastImageLoadError { get; private set; }

    partial void OnKindChanged(StudioLayerKind value)
    {
        OnPropertyChanged(nameof(IsImageLayer));
        OnPropertyChanged(nameof(IsTextLayer));
        OnPropertyChanged(nameof(IsShapeLayer));
        OnPropertyChanged(nameof(IsDecorationLayer));
        OnPropertyChanged(nameof(UsesPrimaryColor));
        OnPropertyChanged(nameof(UsesSecondaryColor));
        OnPropertyChanged(nameof(UsesChromaKeyTolerance));
        OnPropertyChanged(nameof(KindBadge));
        OnLayerModified?.Invoke();
    }

    partial void OnIsVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(VisibilityGlyph));
        OnLayerModified?.Invoke();
    }

    partial void OnNameChanged(string value) => OnLayerModified?.Invoke();
    partial void OnOpacityChanged(double value) => OnLayerModified?.Invoke();
    partial void OnScaleChanged(double value) => OnLayerModified?.Invoke();
    partial void OnRotationDegreesChanged(double value) => OnLayerModified?.Invoke();
    partial void OnNormalizedXChanged(double value) => OnLayerModified?.Invoke();
    partial void OnNormalizedYChanged(double value) => OnLayerModified?.Invoke();
    partial void OnPrimaryColorHexChanged(string value) => OnLayerModified?.Invoke();

    partial void OnSecondaryColorHexChanged(string value) => OnLayerModified?.Invoke();

    partial void OnGlowIntensityChanged(double value)
    {
        OnPropertyChanged(nameof(UsesSecondaryColor));
        OnLayerModified?.Invoke();
    }

    partial void OnImagePathChanged(string value)
    {
        InvalidateBitmapCache();
        OnLayerModified?.Invoke();
    }

    partial void OnFlipHorizontalChanged(bool value) => OnLayerModified?.Invoke();

    partial void OnBgRemovalModeChanged(string value)
    {
        InvalidateBitmapCache();
        OnPropertyChanged(nameof(UsesChromaKeyTolerance));
        OnLayerModified?.Invoke();
    }

    partial void OnBgRemovalToleranceChanged(int value)
    {
        InvalidateBitmapCache();
        OnLayerModified?.Invoke();
    }

    partial void OnTextContentChanged(string value) => OnLayerModified?.Invoke();
    partial void OnFontFamilyNameChanged(string value) => OnLayerModified?.Invoke();
    partial void OnFontSizeChanged(double value) => OnLayerModified?.Invoke();
    partial void OnIsBoldChanged(bool value) => OnLayerModified?.Invoke();
    partial void OnIsItalicChanged(bool value) => OnLayerModified?.Invoke();
    partial void OnStrokeThicknessChanged(double value) => OnLayerModified?.Invoke();
    partial void OnShapeTypeChanged(string value) => OnLayerModified?.Invoke();
    partial void OnShapeWidthRatioChanged(double value) => OnLayerModified?.Invoke();
    partial void OnShapeHeightRatioChanged(double value) => OnLayerModified?.Invoke();
    partial void OnFillOpacityChanged(double value) => OnLayerModified?.Invoke();
    partial void OnCornerRadiusChanged(double value) => OnLayerModified?.Invoke();
    partial void OnDecorationTypeChanged(string value) => OnLayerModified?.Invoke();

    public void InvalidateBitmapCache()
    {
        _cachedProcessedImage = null;
    }

    public BitmapSource? GetProcessedBitmap()
    {
        if (Kind != StudioLayerKind.Image || string.IsNullOrWhiteSpace(ImagePath) || !File.Exists(ImagePath))
        {
            LastImageLoadError = null;
            return null;
        }

        if (_cachedProcessedImage is not null &&
            string.Equals(_cachedSourcePath, ImagePath, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_cachedBgRemovalMode, BgRemovalMode, StringComparison.OrdinalIgnoreCase) &&
            _cachedBgRemovalTolerance == BgRemovalTolerance)
        {
            return _cachedProcessedImage;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(ImagePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            var bgra = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int width = bgra.PixelWidth;
            int height = bgra.PixelHeight;
            int stride = width * 4;
            var pixels = new byte[stride * height];
            bgra.CopyPixels(pixels, stride, 0);

            ColorMath.ApplyChromaKeyAndPremultiply(pixels, BgRemovalMode, BgRemovalTolerance, width, height);

            var processed = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            processed.Freeze();

            _cachedProcessedImage = processed;
            _cachedSourcePath = ImagePath;
            _cachedBgRemovalMode = BgRemovalMode;
            _cachedBgRemovalTolerance = BgRemovalTolerance;
            LastImageLoadError = null;
            return processed;
        }
        catch (Exception ex)
        {
            LastImageLoadError = $"Arquivo de imagem inválido ({Path.GetFileName(ImagePath)}): {ex.Message}";
            _cachedProcessedImage = null;
            return null;
        }
    }

    public StudioLayerVm Clone()
    {
        return new StudioLayerVm
        {
            Kind = Kind,
            Name = $"{Name} (cópia)",
            IsVisible = IsVisible,
            Opacity = Opacity,
            Scale = Scale,
            RotationDegrees = RotationDegrees,
            NormalizedX = Math.Clamp(NormalizedX + 0.03, 0.0, 1.0),
            NormalizedY = Math.Clamp(NormalizedY + 0.03, 0.0, 1.0),
            PrimaryColorHex = PrimaryColorHex,
            SecondaryColorHex = SecondaryColorHex,
            GlowIntensity = GlowIntensity,
            ImagePath = ImagePath,
            FlipHorizontal = FlipHorizontal,
            BgRemovalMode = BgRemovalMode,
            BgRemovalTolerance = BgRemovalTolerance,
            TextContent = TextContent,
            FontFamilyName = FontFamilyName,
            FontSize = FontSize,
            IsBold = IsBold,
            IsItalic = IsItalic,
            StrokeThickness = StrokeThickness,
            ShapeType = ShapeType,
            ShapeWidthRatio = ShapeWidthRatio,
            ShapeHeightRatio = ShapeHeightRatio,
            FillOpacity = FillOpacity,
            CornerRadius = CornerRadius,
            DecorationType = DecorationType
        };
    }
}

public sealed partial class WallpaperStudioViewModel : ObservableObject
{
    private readonly WallpaperService _wallpaperService;
    private readonly WallpaperUploadService _uploadService;
    private readonly AppPaths _paths;
    private readonly ILogService _log;
    private BitmapSource? _cachedBackgroundImage;
    private string? _cachedBackgroundPath;

    public WallpaperStudioViewModel(
        WallpaperService wallpaperService,
        WallpaperUploadService uploadService,
        AppPaths paths,
        ILogService log)
    {
        _wallpaperService = wallpaperService;
        _uploadService = uploadService;
        _paths = paths;
        _log = log;

        InitializeDefaultLayers();
        RefreshLocalLibrary();
        RegeneratePreview();
    }

    public ObservableCollection<LocalWallpaperEntry> LocalWallpapers { get; } = [];
    public ObservableCollection<StudioLayerVm> Layers { get; } = [];

    public string[] ResolutionOptions { get; } = ["1920x1080", "2560x1440", "3840x2160"];
    public string[] StudioThemePresets { get; } =
    [
        "Classic Miku",
        "Sakura Miku",
        "Snow Miku",
        "Cyber Neon",
        "Midnight Dark"
    ];

    public string[] BgRemovalModes { get; } =
    [
        ColorMath.ChromaModeNone,
        ColorMath.ChromaModeAutoCorner,
        ColorMath.ChromaModeRemoveBlack,
        ColorMath.ChromaModeRemoveWhite
    ];

    public string[] ShapeTypes { get; } =
    [
        "RoundedRect",
        "Rectangle",
        "Circle",
        "Ellipse",
        "Triangle",
        "Star",
        "Diamond",
        "Hexagon",
        "Line"
    ];

    public string[] DecorationTypes { get; } =
    [
        "CyberGrid",
        "CornerBrackets",
        "Scanlines",
        "BokehCircles",
        "RadialGlow",
        "NeonFrame",
        "DiagonalStripes",
        "Starfield"
    ];

    public string[] FontFamilies { get; } =
    [
        "Segoe UI",
        "Consolas",
        "Bahnschrift",
        "Impact",
        "Georgia",
        "Calibri"
    ];

    [ObservableProperty]
    private StudioLayerVm? _selectedLayer;

    [ObservableProperty]
    private string _selectedResolution = "1920x1080";

    [ObservableProperty]
    private string _selectedThemePreset = "Classic Miku";

    [ObservableProperty]
    private string _primaryColorHex = "#0B151E";

    [ObservableProperty]
    private string _secondaryColorHex = "#39C5BB";

    [ObservableProperty]
    private double _gradientAngle = 135;

    [ObservableProperty]
    private string _backgroundImagePath = string.Empty;

    [ObservableProperty]
    private double _backgroundOpacity = 1.0;

    [ObservableProperty]
    private double _backgroundDimOpacity = 0.25;

    [ObservableProperty]
    private double _backgroundBlurRadius = 6;

    [ObservableProperty]
    private bool _showCyberGrid = true;

    [ObservableProperty]
    private ImageSource? _previewBitmap;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _uploadedShareUrl = string.Empty;

    private void InitializeDefaultLayers()
    {
        AddLayerInternal(new StudioLayerVm
        {
            Kind = StudioLayerKind.Decoration,
            Name = "Grade Cyber",
            DecorationType = "CyberGrid",
            Opacity = 0.40,
            PrimaryColorHex = "#39C5BB",
            SecondaryColorHex = "#FFFFFF"
        }, select: false);

        AddLayerInternal(new StudioLayerVm
        {
            Kind = StudioLayerKind.Shape,
            Name = "Moldura Neon",
            ShapeType = "RoundedRect",
            NormalizedX = 0.5,
            NormalizedY = 0.5,
            ShapeWidthRatio = 0.88,
            ShapeHeightRatio = 0.84,
            CornerRadius = 28,
            FillOpacity = 0.12,
            StrokeThickness = 2.5,
            Opacity = 0.80,
            PrimaryColorHex = "#0B151E",
            SecondaryColorHex = "#39C5BB",
            GlowIntensity = 0.35
        }, select: false);

        AddLayerInternal(new StudioLayerVm
        {
            Kind = StudioLayerKind.Text,
            Name = "WIN39 // 39",
            TextContent = "WIN39 // 39",
            FontFamilyName = "Segoe UI",
            FontSize = 68,
            IsBold = true,
            NormalizedX = 0.5,
            NormalizedY = 0.86,
            PrimaryColorHex = "#FFFFFF",
            SecondaryColorHex = "#39C5BB",
            StrokeThickness = 2.0,
            GlowIntensity = 0.45
        }, select: true);
    }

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
    partial void OnGradientAngleChanged(double value) => RegeneratePreview();
    partial void OnBackgroundImagePathChanged(string value)
    {
        _cachedBackgroundImage = null;
        RegeneratePreview();
    }
    partial void OnBackgroundOpacityChanged(double value) => RegeneratePreview();
    partial void OnBackgroundDimOpacityChanged(double value) => RegeneratePreview();
    partial void OnBackgroundBlurRadiusChanged(double value) => RegeneratePreview();
    partial void OnShowCyberGridChanged(bool value) => RegeneratePreview();

    [RelayCommand]
    private void PickBackgroundImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Selecionar imagem de fundo para o Estúdio",
            Filter = "Imagens (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp"
        };
        if (dialog.ShowDialog() == true)
        {
            BackgroundImagePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void BrowseBackgroundOnline()
    {
        var picked = MediaPickerWindow.PickOnline(
            _paths,
            _log,
            "Win39 — Buscar Fundo para Estúdio",
            "pinterest",
            "anime aesthetic wallpaper");
        if (!string.IsNullOrWhiteSpace(picked) && File.Exists(picked))
        {
            BackgroundImagePath = picked;
            StatusMessage = $"Fundo carregado: {Path.GetFileName(picked)}";
        }
    }

    [RelayCommand]
    private void ClearBackgroundImage() => BackgroundImagePath = string.Empty;

    [RelayCommand]
    private void AddImageLayer()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Adicionar PNGs / Stickers (selecione um ou mais)",
            Filter = "Imagens (*.png;*.webp;*.jpg;*.jpeg;*.bmp)|*.png;*.webp;*.jpg;*.jpeg;*.bmp",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0)
            return;

        int index = 0;
        foreach (var file in dialog.FileNames)
        {
            double offset = (index % 5) * 0.04;
            var layer = new StudioLayerVm
            {
                Kind = StudioLayerKind.Image,
                Name = Path.GetFileNameWithoutExtension(file),
                ImagePath = file,
                Scale = 0.85,
                Opacity = 1.0,
                NormalizedX = Math.Clamp(0.5 + offset, 0.1, 0.9),
                NormalizedY = Math.Clamp(0.5 + offset, 0.1, 0.9),
                BgRemovalMode = ColorMath.ChromaModeNone,
                BgRemovalTolerance = 36
            };
            AddLayerInternal(layer, select: true);
            index++;
        }

        RegeneratePreview();
        if (SelectedLayer?.LastImageLoadError is string err)
        {
            StatusMessage = err;
        }
        else
        {
            StatusMessage = $"{dialog.FileNames.Length} PNG(s) adicionado(s) em camadas.";
        }
    }

    [RelayCommand]
    private void AddOnlineImageLayer()
    {
        var picked = MediaPickerWindow.PickOnline(
            _paths,
            _log,
            "Win39 — Buscar PNG / Sticker Online",
            "pinterest",
            "hatsune miku png render");
        if (string.IsNullOrWhiteSpace(picked) || !File.Exists(picked))
            return;

        var layer = new StudioLayerVm
        {
            Kind = StudioLayerKind.Image,
            Name = Path.GetFileNameWithoutExtension(picked),
            ImagePath = picked,
            Scale = 0.85,
            Opacity = 1.0,
            BgRemovalMode = ColorMath.ChromaModeAutoCorner,
            BgRemovalTolerance = 36
        };
        AddLayerInternal(layer, select: true);
        RegeneratePreview();

        StatusMessage = layer.LastImageLoadError is string err
            ? err
            : $"Imagem '{layer.Name}' adicionada! Se tiver fundo sólido, ajuste 'Remover Fundo' na camada.";
    }

    [RelayCommand]
    private void AddTextLayer()
    {
        int count = Layers.Count(l => l.Kind == StudioLayerKind.Text) + 1;
        var layer = new StudioLayerVm
        {
            Kind = StudioLayerKind.Text,
            Name = $"Texto {count}",
            TextContent = $"TEXTO {count}",
            FontFamilyName = "Segoe UI",
            FontSize = 64,
            IsBold = true,
            NormalizedX = 0.5,
            NormalizedY = Math.Clamp(0.25 + (count * 0.10), 0.15, 0.85),
            PrimaryColorHex = "#FFFFFF",
            SecondaryColorHex = SecondaryColorHex,
            StrokeThickness = 1.5,
            GlowIntensity = 0.35
        };
        AddLayerInternal(layer, select: true);
        RegeneratePreview();
    }

    [RelayCommand]
    private void AddShapeLayer(string? shapeType)
    {
        var chosenShape = string.IsNullOrWhiteSpace(shapeType) ? "RoundedRect" : shapeType;
        int count = Layers.Count(l => l.Kind == StudioLayerKind.Shape) + 1;
        var layer = new StudioLayerVm
        {
            Kind = StudioLayerKind.Shape,
            Name = $"{chosenShape} {count}",
            ShapeType = chosenShape,
            NormalizedX = 0.5,
            NormalizedY = 0.5,
            ShapeWidthRatio = chosenShape == "Line" ? 0.50 : 0.28,
            ShapeHeightRatio = chosenShape == "Circle" ? 0.28 : 0.24,
            FillOpacity = 0.45,
            StrokeThickness = 3.0,
            CornerRadius = 24,
            Opacity = 0.90,
            PrimaryColorHex = SecondaryColorHex,
            SecondaryColorHex = "#FFFFFF",
            GlowIntensity = 0.25
        };
        AddLayerInternal(layer, select: true);
        RegeneratePreview();
    }

    [RelayCommand]
    private void AddDecorationLayer(string? decorationType)
    {
        var chosen = string.IsNullOrWhiteSpace(decorationType) ? "BokehCircles" : decorationType;
        var layer = new StudioLayerVm
        {
            Kind = StudioLayerKind.Decoration,
            Name = chosen,
            DecorationType = chosen,
            Opacity = 0.65,
            PrimaryColorHex = SecondaryColorHex,
            SecondaryColorHex = "#FFFFFF",
            Scale = 1.0
        };
        AddLayerInternal(layer, select: true);
        RegeneratePreview();
    }

    [RelayCommand]
    private void MoveLayerUp(StudioLayerVm? target)
    {
        var layer = target ?? SelectedLayer;
        if (layer is null) return;
        int idx = Layers.IndexOf(layer);
        if (idx >= 0 && idx < Layers.Count - 1)
        {
            Layers.Move(idx, idx + 1);
            SelectedLayer = layer;
            RegeneratePreview();
        }
    }

    [RelayCommand]
    private void MoveLayerDown(StudioLayerVm? target)
    {
        var layer = target ?? SelectedLayer;
        if (layer is null) return;
        int idx = Layers.IndexOf(layer);
        if (idx > 0)
        {
            Layers.Move(idx, idx - 1);
            SelectedLayer = layer;
            RegeneratePreview();
        }
    }

    [RelayCommand]
    private void ToggleLayerVisibility(StudioLayerVm? target)
    {
        var layer = target ?? SelectedLayer;
        if (layer is null) return;
        layer.IsVisible = !layer.IsVisible;
    }

    [RelayCommand]
    private void DuplicateSelectedLayer()
    {
        if (SelectedLayer is null) return;
        var copy = SelectedLayer.Clone();
        AddLayerInternal(copy, select: true);
        RegeneratePreview();
    }

    [RelayCommand]
    private void DeleteLayer(StudioLayerVm? target)
    {
        var layer = target ?? SelectedLayer;
        if (layer is null) return;
        int idx = Layers.IndexOf(layer);
        if (idx < 0) return;
        Layers.RemoveAt(idx);
        SelectedLayer = Layers.Count > 0 ? Layers[Math.Clamp(idx - 1, 0, Layers.Count - 1)] : null;
        RegeneratePreview();
    }

    [RelayCommand]
    private void ResetSelectedLayerPosition()
    {
        if (SelectedLayer is null) return;
        SelectedLayer.NormalizedX = 0.5;
        SelectedLayer.NormalizedY = 0.5;
        SelectedLayer.RotationDegrees = 0;
    }

    public void MoveSelectedLayerByDelta(double deltaNormX, double deltaNormY)
    {
        if (SelectedLayer is null) return;
        SelectedLayer.NormalizedX = Math.Clamp(SelectedLayer.NormalizedX + deltaNormX, -0.3, 1.3);
        SelectedLayer.NormalizedY = Math.Clamp(SelectedLayer.NormalizedY + deltaNormY, -0.3, 1.3);
    }

    public void ScaleSelectedLayerByDelta(double deltaScale)
    {
        if (SelectedLayer is null) return;
        SelectedLayer.Scale = Math.Clamp(SelectedLayer.Scale + deltaScale, 0.05, 3.0);
    }

    [RelayCommand]
    private void ExportOnly()
    {
        var path = ExportStudioPng();
        if (path is not null)
        {
            StatusMessage = $"Wallpaper criado e salvo em {path}!";
        }
    }

    [RelayCommand]
    private void ExportAndApplyDesktop()
    {
        var path = ExportStudioPng();
        if (path is null) return;

        var ok = _wallpaperService.ApplyWallpaper(path);
        StatusMessage = ok
            ? $"Wallpaper criado e aplicado na Área de Trabalho! ({Path.GetFileName(path)})"
            : $"Salvo em {path}, não foi possível aplicar automaticamente.";
    }

    [RelayCommand]
    private void ExportAndApplyLockScreen()
    {
        var path = ExportStudioPng();
        if (path is null) return;

        _wallpaperService.ApplyLockScreenWallpaper(path);
        StatusMessage = $"Wallpaper criado e aplicado na Tela de Bloqueio! ({Path.GetFileName(path)})";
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
            Title = "Importar Wallpaper para a Biblioteca Win39",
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
            StatusMessage = $"Importado '{Path.GetFileName(dest)}' na biblioteca Win39!";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erro ao importar: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ApplySavedDesktop(LocalWallpaperEntry? entry)
    {
        if (entry is null) return;
        try
        {
            var ok = _wallpaperService.ApplyWallpaper(entry.FilePath);
            StatusMessage = ok ? $"Aplicado '{entry.FileName}' como wallpaper!" : "Não foi possível definir o wallpaper.";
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
            StatusMessage = $"Aplicado '{entry.FileName}' na Tela de Bloqueio!";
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

        var confirm = MessageBox.Show(
            $"A imagem '{entry.FileName}' será enviada para o serviço público anônimo de terceiros catbox.moe.\n\n" +
            "Aviso de privacidade: qualquer pessoa com o link gerado poderá acessar o arquivo, e o Win39 não tem controle de remoção sobre arquivos hospedados no Catbox.\n\n" +
            "Deseja continuar com o upload?",
            "Win39 — Confirmar upload externo (Catbox)",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            StatusMessage = "Upload para Catbox cancelado.";
            return;
        }

        IsBusy = true;
        StatusMessage = $"Enviando '{entry.FileName}' para Catbox...";
        try
        {
            var url = await _uploadService.UploadToCatboxAsync(entry.FilePath);
            UploadedShareUrl = url;
            Clipboard.SetText(url);
            StatusMessage = $"Enviado! Link copiado: {url}";
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(WallpaperStudioViewModel), $"Upload error: {ex.Message}");
            StatusMessage = $"Erro no upload: {ex.Message}";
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
        StatusMessage = "Link copiado para a área de transferência!";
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

    [RelayCommand]
    private void OpenDownloadsFolder()
    {
        try
        {
            Directory.CreateDirectory(_wallpaperService.DownloadDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", _wallpaperService.DownloadDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private void AddLayerInternal(StudioLayerVm layer, bool select)
    {
        layer.OnLayerModified = RegeneratePreview;
        Layers.Add(layer);
        if (select)
        {
            SelectedLayer = layer;
        }
    }

    private string? ExportStudioPng()
    {
        try
        {
            Directory.CreateDirectory(_wallpaperService.DownloadDirectory);
            var (w, h) = ParseResolution(SelectedResolution);
            var bmp = RenderComposition(w, h);
            var outputPath = Path.Combine(
                _wallpaperService.DownloadDirectory,
                $"win39-studio-{DateTime.UtcNow:yyyyMMdd-HHmmss}.png");

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(outputPath))
            {
                encoder.Save(fs);
            }

            RefreshLocalLibrary();
            return outputPath;
        }
        catch (Exception ex)
        {
            _log.Error(nameof(WallpaperStudioViewModel), "Failed to export studio wallpaper.", ex);
            StatusMessage = $"Erro ao exportar: {ex.Message}";
            return null;
        }
    }

    public void RegeneratePreview()
    {
        try
        {
            var (targetW, targetH) = ParseResolution(SelectedResolution);
            int previewW = 960;
            int previewH = Math.Max(360, (int)Math.Round(previewW * ((double)targetH / targetW)));
            PreviewBitmap = RenderComposition(previewW, previewH);
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(WallpaperStudioViewModel), $"Preview render warning: {ex.Message}");
        }
    }

    private BitmapSource RenderComposition(int width, int height)
    {
        double unitScale = width / 1920.0;
        var primary = ParseColorOrFallback(PrimaryColorHex, Color.FromRgb(11, 21, 30));
        var secondary = ParseColorOrFallback(SecondaryColorHex, Color.FromRgb(57, 197, 187));

        var rootVisual = new ContainerVisual();

        // 1. Background gradient base
        var bgBaseVisual = new DrawingVisual();
        using (var dc = bgBaseVisual.RenderOpen())
        {
            double rad = GradientAngle * Math.PI / 180.0;
            var start = new Point(0.5 - (0.5 * Math.Cos(rad)), 0.5 - (0.5 * Math.Sin(rad)));
            var end = new Point(0.5 + (0.5 * Math.Cos(rad)), 0.5 + (0.5 * Math.Sin(rad)));
            var gradient = new LinearGradientBrush(primary, secondary, start, end);
            dc.DrawRectangle(gradient, null, new Rect(0, 0, width, height));

            if (ShowCyberGrid)
            {
                DrawGridOverlay(dc, width, height, secondary, 0.14);
            }
        }
        rootVisual.Children.Add(bgBaseVisual);

        // 2. Optional Background Image with Opacity + Blur + Dim
        var bgBmp = GetCachedBackgroundBitmap();
        if (bgBmp is not null)
        {
            var bgImgVisual = new DrawingVisual();
            if (BackgroundBlurRadius > 0.5)
            {
                bgImgVisual.Effect = new BlurEffect { Radius = BackgroundBlurRadius * unitScale };
            }

            using (var dc = bgImgVisual.RenderOpen())
            {
                dc.PushOpacity(Math.Clamp(BackgroundOpacity, 0.0, 1.0));
                double scale = Math.Max((double)width / bgBmp.PixelWidth, (double)height / bgBmp.PixelHeight);
                double drawW = bgBmp.PixelWidth * scale;
                double drawH = bgBmp.PixelHeight * scale;
                double x = (width - drawW) / 2.0;
                double y = (height - drawH) / 2.0;
                dc.DrawImage(bgBmp, new Rect(x, y, drawW, drawH));
                dc.Pop();
            }
            rootVisual.Children.Add(bgImgVisual);

            if (BackgroundDimOpacity > 0.01)
            {
                var dimVisual = new DrawingVisual();
                using var dc = dimVisual.RenderOpen();
                var dimBrush = new SolidColorBrush(Color.FromArgb(
                    (byte)(Math.Clamp(BackgroundDimOpacity, 0, 0.9) * 255),
                    0, 0, 0));
                dc.DrawRectangle(dimBrush, null, new Rect(0, 0, width, height));
                rootVisual.Children.Add(dimVisual);
            }
        }

        // 3. Multi-layer stack in Z-order (index 0 at bottom -> Count-1 on top)
        foreach (var layer in Layers)
        {
            if (!layer.IsVisible || layer.Opacity <= 0.001)
                continue;

            var layerVisual = RenderLayerVisual(layer, width, height, unitScale);
            if (layerVisual is not null)
            {
                rootVisual.Children.Add(layerVisual);
            }
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(rootVisual);
        rtb.Freeze();
        return rtb;
    }

    private Visual? RenderLayerVisual(StudioLayerVm layer, int width, int height, double unitScale)
    {
        var visual = new DrawingVisual();
        if (layer.GlowIntensity > 0.01)
        {
            var glowColor = ParseColorOrFallback(layer.SecondaryColorHex, Color.FromRgb(57, 197, 187));
            visual.Effect = new DropShadowEffect
            {
                Color = glowColor,
                BlurRadius = 28.0 * unitScale * Math.Clamp(layer.GlowIntensity, 0.0, 1.0),
                ShadowDepth = 0,
                Opacity = Math.Clamp(layer.GlowIntensity, 0.0, 1.0)
            };
        }

        using (var dc = visual.RenderOpen())
        {
            dc.PushOpacity(Math.Clamp(layer.Opacity, 0.0, 1.0));
            double cx = layer.NormalizedX * width;
            double cy = layer.NormalizedY * height;

            var transformGroup = new TransformGroup();
            if (layer.FlipHorizontal && layer.Kind == StudioLayerKind.Image)
            {
                transformGroup.Children.Add(new ScaleTransform(-1, 1, cx, cy));
            }
            if (Math.Abs(layer.RotationDegrees) > 0.01)
            {
                transformGroup.Children.Add(new RotateTransform(layer.RotationDegrees, cx, cy));
            }

            if (transformGroup.Children.Count > 0)
            {
                dc.PushTransform(transformGroup);
            }

            switch (layer.Kind)
            {
                case StudioLayerKind.Image:
                    DrawImageLayer(dc, layer, width, height, cx, cy);
                    break;
                case StudioLayerKind.Text:
                    DrawTextLayer(dc, layer, unitScale, cx, cy);
                    break;
                case StudioLayerKind.Shape:
                    DrawShapeLayer(dc, layer, width, height, unitScale, cx, cy);
                    break;
                case StudioLayerKind.Decoration:
                    DrawDecorationLayer(dc, layer, width, height, unitScale, cx, cy);
                    break;
            }

            if (transformGroup.Children.Count > 0)
            {
                dc.Pop();
            }
            dc.Pop();
        }

        return visual;
    }

    private static void DrawImageLayer(DrawingContext dc, StudioLayerVm layer, int width, int height, double cx, double cy)
    {
        var bmp = layer.GetProcessedBitmap();
        if (bmp is null) return;

        double fitRatio = Math.Min((width * 0.55) / bmp.PixelWidth, (height * 0.65) / bmp.PixelHeight);
        double scale = Math.Clamp(layer.Scale, 0.05, 3.0);
        double drawW = bmp.PixelWidth * fitRatio * scale;
        double drawH = bmp.PixelHeight * fitRatio * scale;
        dc.DrawImage(bmp, new Rect(cx - (drawW / 2.0), cy - (drawH / 2.0), drawW, drawH));
    }

    private static void DrawTextLayer(DrawingContext dc, StudioLayerVm layer, double unitScale, double cx, double cy)
    {
        if (string.IsNullOrWhiteSpace(layer.TextContent))
            return;

        var fillColor = ParseColorOrFallback(layer.PrimaryColorHex, Colors.White);
        var strokeColor = ParseColorOrFallback(layer.SecondaryColorHex, Color.FromRgb(57, 197, 187));
        var typeface = new Typeface(
            new FontFamily(string.IsNullOrWhiteSpace(layer.FontFamilyName) ? "Segoe UI" : layer.FontFamilyName),
            layer.IsItalic ? FontStyles.Italic : FontStyles.Normal,
            layer.IsBold ? FontWeights.Bold : FontWeights.Normal,
            FontStretches.Normal);

        double fontPx = Math.Clamp(layer.FontSize, 10, 300) * Math.Clamp(layer.Scale, 0.1, 3.0) * unitScale;
        var ft = new FormattedText(
            layer.TextContent,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            fontPx,
            new SolidColorBrush(fillColor),
            1.0);

        var origin = new Point(cx - (ft.Width / 2.0), cy - (ft.Height / 2.0));
        if (layer.StrokeThickness > 0.05)
        {
            var geo = ft.BuildGeometry(origin);
            var pen = new Pen(new SolidColorBrush(strokeColor), layer.StrokeThickness * unitScale)
            {
                LineJoin = PenLineJoin.Round
            };
            dc.DrawGeometry(new SolidColorBrush(fillColor), pen, geo);
        }
        else
        {
            dc.DrawText(ft, origin);
        }
    }

    private static void DrawShapeLayer(
        DrawingContext dc,
        StudioLayerVm layer,
        int width,
        int height,
        double unitScale,
        double cx,
        double cy)
    {
        var fillColor = ParseColorOrFallback(layer.PrimaryColorHex, Color.FromRgb(57, 197, 187));
        var strokeColor = ParseColorOrFallback(layer.SecondaryColorHex, Colors.White);
        var fillAlpha = (byte)(Math.Clamp(layer.FillOpacity, 0.0, 1.0) * 255);
        var fillBrush = fillAlpha > 0
            ? new SolidColorBrush(Color.FromArgb(fillAlpha, fillColor.R, fillColor.G, fillColor.B))
            : null;
        Pen? strokePen = layer.StrokeThickness > 0.05
            ? new Pen(new SolidColorBrush(strokeColor), layer.StrokeThickness * unitScale) { LineJoin = PenLineJoin.Round }
            : null;

        double scale = Math.Clamp(layer.Scale, 0.05, 3.0);
        double w = Math.Clamp(layer.ShapeWidthRatio, 0.02, 1.2) * width * scale;
        double h = Math.Clamp(layer.ShapeHeightRatio, 0.02, 1.2) * height * scale;
        var rect = new Rect(cx - (w / 2.0), cy - (h / 2.0), w, h);

        switch (layer.ShapeType)
        {
            case "Rectangle":
                dc.DrawRectangle(fillBrush, strokePen, rect);
                break;
            case "Circle":
            {
                double r = Math.Min(w, h) / 2.0;
                dc.DrawEllipse(fillBrush, strokePen, new Point(cx, cy), r, r);
                break;
            }
            case "Ellipse":
                dc.DrawEllipse(fillBrush, strokePen, new Point(cx, cy), w / 2.0, h / 2.0);
                break;
            case "Line":
            {
                var pen = strokePen ?? new Pen(new SolidColorBrush(fillColor), Math.Max(2.0, layer.StrokeThickness) * unitScale);
                dc.DrawLine(pen, new Point(cx - (w / 2.0), cy), new Point(cx + (w / 2.0), cy));
                break;
            }
            case "Triangle":
                dc.DrawGeometry(fillBrush, strokePen, BuildPolygon(cx, cy, w / 2.0, h / 2.0, 3, -Math.PI / 2.0));
                break;
            case "Diamond":
                dc.DrawGeometry(fillBrush, strokePen, BuildPolygon(cx, cy, w / 2.0, h / 2.0, 4, -Math.PI / 2.0));
                break;
            case "Hexagon":
                dc.DrawGeometry(fillBrush, strokePen, BuildPolygon(cx, cy, w / 2.0, h / 2.0, 6, 0.0));
                break;
            case "Star":
                dc.DrawGeometry(fillBrush, strokePen, BuildStarGeometry(cx, cy, Math.Min(w, h) / 2.0, Math.Min(w, h) * 0.21, 5));
                break;
            default: // RoundedRect
            {
                double cr = Math.Clamp(layer.CornerRadius * unitScale, 0, Math.Min(w, h) / 2.0);
                dc.DrawRoundedRectangle(fillBrush, strokePen, rect, cr, cr);
                break;
            }
        }
    }

    private static void DrawDecorationLayer(
        DrawingContext dc,
        StudioLayerVm layer,
        int width,
        int height,
        double unitScale,
        double cx,
        double cy)
    {
        var c1 = ParseColorOrFallback(layer.PrimaryColorHex, Color.FromRgb(57, 197, 187));
        var c2 = ParseColorOrFallback(layer.SecondaryColorHex, Colors.White);
        double scale = Math.Clamp(layer.Scale, 0.2, 2.5);

        switch (layer.DecorationType)
        {
            case "CornerBrackets":
            {
                double pad = 48 * unitScale;
                double arm = 90 * unitScale * scale;
                var pen = new Pen(new SolidColorBrush(c1), Math.Max(3, 4 * unitScale));
                // Top-left
                dc.DrawLine(pen, new Point(pad, pad), new Point(pad + arm, pad));
                dc.DrawLine(pen, new Point(pad, pad), new Point(pad, pad + arm));
                // Top-right
                dc.DrawLine(pen, new Point(width - pad, pad), new Point(width - pad - arm, pad));
                dc.DrawLine(pen, new Point(width - pad, pad), new Point(width - pad, pad + arm));
                // Bottom-left
                dc.DrawLine(pen, new Point(pad, height - pad), new Point(pad + arm, height - pad));
                dc.DrawLine(pen, new Point(pad, height - pad), new Point(pad, height - pad - arm));
                // Bottom-right
                dc.DrawLine(pen, new Point(width - pad, height - pad), new Point(width - pad - arm, height - pad));
                dc.DrawLine(pen, new Point(width - pad, height - pad), new Point(width - pad, height - pad - arm));
                break;
            }
            case "Scanlines":
            {
                double step = Math.Max(4, 10 * unitScale * scale);
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(95, c1.R, c1.G, c1.B)), Math.Max(1.0, 2.0 * unitScale));
                for (double y = 0; y < height; y += step)
                {
                    dc.DrawLine(pen, new Point(0, y), new Point(width, y));
                }
                break;
            }
            case "BokehCircles":
            {
                var rng = new Random(3939);
                for (int i = 0; i < 18; i++)
                {
                    double bx = rng.NextDouble() * width;
                    double by = rng.NextDouble() * height;
                    double br = (35 + rng.NextDouble() * 140) * unitScale * scale;
                    var col = i % 2 == 0 ? c1 : c2;
                    var grad = new RadialGradientBrush(
                        Color.FromArgb(110, col.R, col.G, col.B),
                        Color.FromArgb(0, col.R, col.G, col.B));
                    dc.DrawEllipse(grad, null, new Point(bx, by), br, br);
                }
                break;
            }
            case "RadialGlow":
            {
                double rx = width * 0.42 * scale;
                double ry = height * 0.48 * scale;
                var grad = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.5, 0.5),
                    Center = new Point(0.5, 0.5),
                    RadiusX = 0.5,
                    RadiusY = 0.5
                };
                grad.GradientStops.Add(new GradientStop(Color.FromArgb(190, c2.R, c2.G, c2.B), 0.0));
                grad.GradientStops.Add(new GradientStop(Color.FromArgb(110, c1.R, c1.G, c1.B), 0.55));
                grad.GradientStops.Add(new GradientStop(Color.FromArgb(0, c1.R, c1.G, c1.B), 1.0));
                dc.DrawEllipse(grad, null, new Point(cx, cy), rx, ry);
                break;
            }
            case "NeonFrame":
            {
                double inset = 54 * unitScale;
                var penOuter = new Pen(new SolidColorBrush(c1), Math.Max(2, 3 * unitScale));
                var penInner = new Pen(new SolidColorBrush(Color.FromArgb(160, c2.R, c2.G, c2.B)), Math.Max(1, 1.5 * unitScale));
                dc.DrawRoundedRectangle(null, penOuter, new Rect(inset, inset, width - (inset * 2), height - (inset * 2)), 20 * unitScale, 20 * unitScale);
                dc.DrawRoundedRectangle(null, penInner, new Rect(inset * 1.4, inset * 1.4, width - (inset * 2.8), height - (inset * 2.8)), 12 * unitScale, 12 * unitScale);
                break;
            }
            case "DiagonalStripes":
            {
                double step = Math.Max(18, 48 * unitScale * scale);
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(70, c1.R, c1.G, c1.B)), Math.Max(4, 12 * unitScale));
                for (double x = -height; x < width + height; x += step)
                {
                    dc.DrawLine(pen, new Point(x, 0), new Point(x + height, height));
                }
                break;
            }
            case "Starfield":
            {
                var rng = new Random(39039);
                for (int i = 0; i < 42; i++)
                {
                    double sx = rng.NextDouble() * width;
                    double sy = rng.NextDouble() * height;
                    double sr = (6 + rng.NextDouble() * 18) * unitScale * scale;
                    var col = i % 3 == 0 ? c1 : c2;
                    var brush = new SolidColorBrush(Color.FromArgb(190, col.R, col.G, col.B));
                    dc.DrawGeometry(brush, null, BuildStarGeometry(sx, sy, sr, sr * 0.25, 4));
                }
                break;
            }
            default: // CyberGrid
                DrawGridOverlay(dc, width, height, c1, 0.35);
                break;
        }
    }

    private static void DrawGridOverlay(DrawingContext dc, int width, int height, Color accent, double opacity)
    {
        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(opacity, 0, 1) * 255), accent.R, accent.G, accent.B)), 1);
        double step = Math.Max(28, width / 24.0);
        for (double gx = 0; gx < width; gx += step)
        {
            dc.DrawLine(gridPen, new Point(gx, 0), new Point(gx, height));
        }
        for (double gy = 0; gy < height; gy += step)
        {
            dc.DrawLine(gridPen, new Point(0, gy), new Point(width, gy));
        }
    }

    private static StreamGeometry BuildPolygon(double cx, double cy, double rx, double ry, int sides, double startAngle)
    {
        var geo = new StreamGeometry();
        using var ctx = geo.Open();
        for (int i = 0; i < sides; i++)
        {
            double angle = startAngle + ((2.0 * Math.PI * i) / sides);
            var pt = new Point(cx + (rx * Math.Cos(angle)), cy + (ry * Math.Sin(angle)));
            if (i == 0) ctx.BeginFigure(pt, isFilled: true, isClosed: true);
            else ctx.LineTo(pt, isStroked: true, isSmoothJoin: false);
        }
        geo.Freeze();
        return geo;
    }

    private static StreamGeometry BuildStarGeometry(double cx, double cy, double outerR, double innerR, int points)
    {
        var geo = new StreamGeometry();
        using var ctx = geo.Open();
        int totalVertices = points * 2;
        for (int i = 0; i < totalVertices; i++)
        {
            double r = (i % 2 == 0) ? outerR : innerR;
            double angle = (-Math.PI / 2.0) + ((Math.PI * i) / points);
            var pt = new Point(cx + (r * Math.Cos(angle)), cy + (r * Math.Sin(angle)));
            if (i == 0) ctx.BeginFigure(pt, isFilled: true, isClosed: true);
            else ctx.LineTo(pt, isStroked: true, isSmoothJoin: false);
        }
        geo.Freeze();
        return geo;
    }

    private BitmapSource? GetCachedBackgroundBitmap()
    {
        if (string.IsNullOrWhiteSpace(BackgroundImagePath) || !File.Exists(BackgroundImagePath))
            return null;

        if (_cachedBackgroundImage is not null &&
            string.Equals(_cachedBackgroundPath, BackgroundImagePath, StringComparison.OrdinalIgnoreCase))
        {
            return _cachedBackgroundImage;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(BackgroundImagePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            _cachedBackgroundImage = bmp;
            _cachedBackgroundPath = BackgroundImagePath;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static (int W, int H) ParseResolution(string res)
    {
        return res switch
        {
            "2560x1440" => (2560, 1440),
            "3840x2160" => (3840, 2160),
            _ => (1920, 1080)
        };
    }

    private static Color ParseColorOrFallback(string? hex, Color fallback)
    {
        return ColorMath.TryParseHex(hex, out var r, out var g, out var b)
            ? Color.FromRgb(r, g, b)
            : fallback;
    }
}
