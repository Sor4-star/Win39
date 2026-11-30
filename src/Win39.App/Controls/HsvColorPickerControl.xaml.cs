using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Win39.Core.Services.Personalization;

namespace Win39.App.Controls;

public partial class HsvColorPickerControl : UserControl
{
    public static readonly DependencyProperty SelectedHexProperty =
        DependencyProperty.Register(
            nameof(SelectedHex),
            typeof(string),
            typeof(HsvColorPickerControl),
            new FrameworkPropertyMetadata(
                "#39C5BB",
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnSelectedHexChanged));

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(
            nameof(Header),
            typeof(string),
            typeof(HsvColorPickerControl),
            new PropertyMetadata("Cor (HSV / HSB)"));

    public static readonly DependencyProperty ShowSwatchesProperty =
        DependencyProperty.Register(
            nameof(ShowSwatches),
            typeof(bool),
            typeof(HsvColorPickerControl),
            new PropertyMetadata(true));

    private bool _isUpdating;

    public HsvColorPickerControl()
    {
        InitializeComponent();
        ApplyFromHex(SelectedHex);
    }

    public string SelectedHex
    {
        get => (string)GetValue(SelectedHexProperty);
        set => SetValue(SelectedHexProperty, value);
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool ShowSwatches
    {
        get => (bool)GetValue(ShowSwatchesProperty);
        set => SetValue(ShowSwatchesProperty, value);
    }

    private static void OnSelectedHexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HsvColorPickerControl control && !control._isUpdating)
        {
            control.ApplyFromHex(e.NewValue as string);
        }
    }

    private void ApplyFromHex(string? hex)
    {
        if (!ColorMath.TryParseHex(hex, out var r, out var g, out var b))
            return;

        _isUpdating = true;
        try
        {
            var (h, s, v) = ColorMath.RgbToHsv(r, g, b);
            HueSlider.Value = Math.Round(h, 1);
            SatSlider.Value = Math.Round(s, 1);
            ValSlider.Value = Math.Round(v, 1);

            var formatted = ColorMath.ToHex(r, g, b);
            if (!string.Equals(HexInputBox.Text, formatted, StringComparison.OrdinalIgnoreCase))
            {
                HexInputBox.Text = formatted;
            }

            UpdateTrackGradientsAndLabels(h, s, v, r, g, b);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private void OnHsvSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isUpdating || HueSlider is null || SatSlider is null || ValSlider is null || HexInputBox is null || PreviewSwatch is null)
            return;

        _isUpdating = true;
        try
        {
            double h = HueSlider.Value;
            double s = SatSlider.Value;
            double v = ValSlider.Value;

            var (r, g, b) = ColorMath.HsvToRgb(h, s, v);
            var hex = ColorMath.ToHex(r, g, b);

            HexInputBox.Text = hex;
            SelectedHex = hex;
            UpdateTrackGradientsAndLabels(h, s, v, r, g, b);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private void OnHexInputChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdating || HueSlider is null || SatSlider is null || ValSlider is null || PreviewSwatch is null)
            return;

        var raw = HexInputBox.Text?.Trim();
        if (!ColorMath.TryParseHex(raw, out var r, out var g, out var b))
            return;

        _isUpdating = true;
        try
        {
            var (h, s, v) = ColorMath.RgbToHsv(r, g, b);
            HueSlider.Value = Math.Round(h, 1);
            SatSlider.Value = Math.Round(s, 1);
            ValSlider.Value = Math.Round(v, 1);
            SelectedHex = ColorMath.ToHex(r, g, b);
            UpdateTrackGradientsAndLabels(h, s, v, r, g, b);
        }
        finally
        {
            _isUpdating = false;
        }
    }

    private void OnSwatchClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            SelectedHex = hex;
            ApplyFromHex(hex);
        }
    }

    private void UpdateTrackGradientsAndLabels(double h, double s, double v, byte r, byte g, byte b)
    {
        var currentColor = Color.FromRgb(r, g, b);
        PreviewSwatch.Background = new SolidColorBrush(currentColor);

        var (sat0R, sat0G, sat0B) = ColorMath.HsvToRgb(h, 0.0, v);
        var (sat1R, sat1G, sat1B) = ColorMath.HsvToRgb(h, 100.0, v);
        SatStartStop.Color = Color.FromRgb(sat0R, sat0G, sat0B);
        SatEndStop.Color = Color.FromRgb(sat1R, sat1G, sat1B);

        var (val1R, val1G, val1B) = ColorMath.HsvToRgb(h, s, 100.0);
        ValEndStop.Color = Color.FromRgb(val1R, val1G, val1B);

        HueValueText.Text = $"{Math.Round(h):0}°";
        SatValueText.Text = $"{Math.Round(s):0}%";
        ValValueText.Text = $"{Math.Round(v):0}%";
    }
}
