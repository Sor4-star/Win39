using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Win39.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        var invert = string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase);
        if (invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v && v == Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        !(value is bool b && b);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        !(value is bool b && b);
}

public sealed class StringEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value as string, parameter as string, StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hasContent = value switch
        {
            null => false,
            string s => !string.IsNullOrWhiteSpace(s),
            int n => n > 0,
            _ => true
        };

        var invert = string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase);
        if (invert)
        {
            hasContent = !hasContent;
        }

        return hasContent ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(hex.Trim());
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
            catch
            {
                // Ignore invalid hex and fall back.
            }
        }

        return Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BytesToSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not long bytes || bytes <= 0)
        {
            return "—";
        }

        if (bytes >= 1024L * 1024L * 1024L)
        {
            return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
        }

        if (bytes >= 1024L * 1024L)
        {
            return $"{bytes / (1024.0 * 1024.0):F1} MB";
        }

        return $"{bytes / 1024.0:F0} KB";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class RiskLevelToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush SafeBrush = CreateFrozen("#22C55E");
    private static readonly SolidColorBrush ModerateBrush = CreateFrozen("#F59E0B");
    private static readonly SolidColorBrush AdvancedBrush = CreateFrozen("#F43F5E");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var risk = (value as string)?.Trim().ToLowerInvariant();
        return risk switch
        {
            "safe" => SafeBrush,
            "moderate" => ModerateBrush,
            _ => AdvancedBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

public sealed class LogLevelToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush InfoBrush = CreateFrozen("#39C5BB");
    private static readonly SolidColorBrush WarnBrush = CreateFrozen("#F59E0B");
    private static readonly SolidColorBrush ErrorBrush = CreateFrozen("#F43F5E");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var level = (value as string)?.Trim().ToUpperInvariant();
        return level switch
        {
            "ERROR" => ErrorBrush,
            "WARN" => WarnBrush,
            _ => InfoBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
