using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Win39.Core.Models;
using Win39.Core.Services.Settings;
using Win39.Core.Services.System;
using Wpf.Ui.Appearance;

namespace Win39.App.Skins;

public sealed class SkinManager
{
    private const string SkinMarkerKey = "Win39SkinId";

    private readonly ILogService? _log;

    public SkinManager(ILogService? log = null)
    {
        _log = log;
    }

    public SkinDefinition? CurrentSkin { get; private set; }

    public event Action<SkinDefinition>? SkinChanged;

    public void ApplySkin(SkinDefinition skin)
    {
        ArgumentNullException.ThrowIfNull(skin);

        var targetSkin = skin;
        ResourceDictionary dictionary;

        try
        {
            dictionary = CreateDictionary(targetSkin);
        }
        catch (Exception ex)
        {
            _log?.Warn(nameof(SkinManager), $"Failed to apply skin '{targetSkin.Id}': {ex.Message}. Falling back to Classic Miku.");
            targetSkin = SkinLoaderService.ClassicMiku;
            dictionary = CreateDictionary(targetSkin);
        }

        if (Application.Current is not null)
        {
            var merged = Application.Current.Resources.MergedDictionaries;
            var existing = merged.FirstOrDefault(d => d.Contains(SkinMarkerKey));
            if (existing is not null)
            {
                var index = merged.IndexOf(existing);
                merged[index] = dictionary;
            }
            else
            {
                merged.Add(dictionary);
            }

            try
            {
                var appTheme = targetSkin.IsLightTheme ? ApplicationTheme.Light : ApplicationTheme.Dark;
                ApplicationThemeManager.Apply(appTheme);
            }
            catch (Exception ex)
            {
                _log?.Warn(nameof(SkinManager), $"Unable to sync WPF-UI base theme for skin '{targetSkin.Id}': {ex.Message}");
            }
        }

        CurrentSkin = targetSkin;
        _log?.Info(nameof(SkinManager), $"Applied skin '{targetSkin.DisplayName}' ({targetSkin.Id}).");
        SkinChanged?.Invoke(targetSkin);
    }

    private static ResourceDictionary CreateDictionary(SkinDefinition skin)
    {
        if (skin.IsBuiltIn)
        {
            var uriPath = skin.Id.ToLowerInvariant() switch
            {
                "classic-miku" => "pack://application:,,,/Win39.App;component/Skins/ClassicMiku.xaml",
                "sakura-miku" => "pack://application:,,,/Win39.App;component/Skins/SakuraMiku.xaml",
                "snow-miku" => "pack://application:,,,/Win39.App;component/Skins/SnowMiku.xaml",
                _ => null
            };

            if (uriPath is not null)
            {
                return new ResourceDictionary { Source = new Uri(uriPath, UriKind.Absolute) };
            }
        }

        var backgroundColor = ParseColor(skin.BackgroundHex, nameof(skin.BackgroundHex));
        var surfaceColor = ParseColor(skin.SurfaceHex, nameof(skin.SurfaceHex));
        var cardColor = ParseColor(skin.CardHex, nameof(skin.CardHex));
        var borderColor = ParseColor(skin.BorderHex, nameof(skin.BorderHex));
        var accentPrimaryColor = ParseColor(skin.AccentPrimaryHex, nameof(skin.AccentPrimaryHex));
        var accentSecondaryColor = ParseColor(skin.AccentSecondaryHex, nameof(skin.AccentSecondaryHex));
        var textPrimaryColor = ParseColor(skin.TextPrimaryHex, nameof(skin.TextPrimaryHex));
        var textSecondaryColor = ParseColor(skin.TextSecondaryHex, nameof(skin.TextSecondaryHex));

        var gradient = new LinearGradientBrush(accentPrimaryColor, accentSecondaryColor, new Point(0, 0), new Point(1, 1));
        gradient.Freeze();

        var dictionary = new ResourceDictionary
        {
            [SkinMarkerKey] = skin.Id,
            ["Win39BackgroundColor"] = backgroundColor,
            ["Win39SurfaceColor"] = surfaceColor,
            ["Win39CardColor"] = cardColor,
            ["Win39BorderColor"] = borderColor,
            ["Win39AccentPrimaryColor"] = accentPrimaryColor,
            ["Win39AccentSecondaryColor"] = accentSecondaryColor,
            ["Win39TextPrimaryColor"] = textPrimaryColor,
            ["Win39TextSecondaryColor"] = textSecondaryColor,
            ["Win39BackgroundBrush"] = CreateFrozenBrush(backgroundColor),
            ["Win39SurfaceBrush"] = CreateFrozenBrush(surfaceColor),
            ["Win39CardBrush"] = CreateFrozenBrush(cardColor),
            ["Win39BorderBrush"] = CreateFrozenBrush(borderColor),
            ["Win39AccentPrimaryBrush"] = CreateFrozenBrush(accentPrimaryColor),
            ["Win39AccentSecondaryBrush"] = CreateFrozenBrush(accentSecondaryColor),
            ["Win39TextPrimaryBrush"] = CreateFrozenBrush(textPrimaryColor),
            ["Win39TextSecondaryBrush"] = CreateFrozenBrush(textSecondaryColor),
            ["Win39AccentGradientBrush"] = gradient
        };

        return dictionary;
    }

    private static Color ParseColor(string hex, string fieldName)
    {
        if (!SkinLoaderService.IsValidHexColor(hex))
        {
            throw new FormatException($"Invalid hex color '{hex}' for {fieldName}.");
        }

        return (Color)ColorConverter.ConvertFromString(hex.Trim());
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
