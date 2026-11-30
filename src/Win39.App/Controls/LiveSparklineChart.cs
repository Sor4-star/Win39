using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Win39.App.Controls;

/// <summary>
/// Pure WPF vector dual-series real-time chart with zero native dependencies.
/// </summary>
public sealed class LiveSparklineChart : FrameworkElement
{
    public static readonly DependencyProperty PrimaryValuesProperty =
        DependencyProperty.Register(
            nameof(PrimaryValues),
            typeof(IReadOnlyList<double>),
            typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSeriesChanged));

    public static readonly DependencyProperty SecondaryValuesProperty =
        DependencyProperty.Register(
            nameof(SecondaryValues),
            typeof(IReadOnlyList<double>),
            typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSeriesChanged));

    public static readonly DependencyProperty PrimaryLabelProperty =
        DependencyProperty.Register(nameof(PrimaryLabel), typeof(string), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata("Series 1", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryLabelProperty =
        DependencyProperty.Register(nameof(SecondaryLabel), typeof(string), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata("Series 2", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PrimaryStrokeProperty =
        DependencyProperty.Register(nameof(PrimaryStroke), typeof(Brush), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(Brushes.MediumTurquoise, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryStrokeProperty =
        DependencyProperty.Register(nameof(SecondaryStroke), typeof(Brush), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(Brushes.HotPink, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LabelBrushProperty =
        DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty =
        DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxValueProperty =
        DependencyProperty.Register(nameof(MaxValue), typeof(double), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AutoScaleProperty =
        DependencyProperty.Register(nameof(AutoScale), typeof(bool), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitSuffixProperty =
        DependencyProperty.Register(nameof(UnitSuffix), typeof(string), typeof(LiveSparklineChart),
            new FrameworkPropertyMetadata("%", FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? PrimaryValues
    {
        get => (IReadOnlyList<double>?)GetValue(PrimaryValuesProperty);
        set => SetValue(PrimaryValuesProperty, value);
    }

    public IReadOnlyList<double>? SecondaryValues
    {
        get => (IReadOnlyList<double>?)GetValue(SecondaryValuesProperty);
        set => SetValue(SecondaryValuesProperty, value);
    }

    public string PrimaryLabel
    {
        get => (string)GetValue(PrimaryLabelProperty);
        set => SetValue(PrimaryLabelProperty, value);
    }

    public string SecondaryLabel
    {
        get => (string)GetValue(SecondaryLabelProperty);
        set => SetValue(SecondaryLabelProperty, value);
    }

    public Brush PrimaryStroke
    {
        get => (Brush)GetValue(PrimaryStrokeProperty);
        set => SetValue(PrimaryStrokeProperty, value);
    }

    public Brush SecondaryStroke
    {
        get => (Brush)GetValue(SecondaryStrokeProperty);
        set => SetValue(SecondaryStrokeProperty, value);
    }

    public Brush LabelBrush
    {
        get => (Brush)GetValue(LabelBrushProperty);
        set => SetValue(LabelBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
    }

    public bool AutoScale
    {
        get => (bool)GetValue(AutoScaleProperty);
        set => SetValue(AutoScaleProperty, value);
    }

    public string UnitSuffix
    {
        get => (string)GetValue(UnitSuffixProperty);
        set => SetValue(UnitSuffixProperty, value);
    }

    private static void OnSeriesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not LiveSparklineChart chart)
        {
            return;
        }

        if (e.OldValue is INotifyCollectionChanged oldCol)
        {
            oldCol.CollectionChanged -= chart.OnCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCol)
        {
            newCol.CollectionChanged += chart.OnCollectionChanged;
        }

        chart.InvalidateVisual();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 40 || height < 40)
        {
            return;
        }

        const double topPad = 24;
        const double bottomPad = 10;
        const double leftPad = 38;
        const double rightPad = 8;

        var plotWidth = width - leftPad - rightPad;
        var plotHeight = height - topPad - bottomPad;
        if (plotWidth <= 10 || plotHeight <= 10)
        {
            return;
        }

        var yMax = ComputeYMax();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        // Legend header
        DrawLegend(dc, typeface, dpi, leftPad, 2);

        // Horizontal gridlines (0%, 50%, 100%)
        var gridPen = new Pen(GridBrush, 1) { DashStyle = DashStyles.Dot };
        for (var i = 0; i <= 2; i++)
        {
            var fraction = i / 2.0;
            var y = topPad + (plotHeight * (1.0 - fraction));
            dc.DrawLine(gridPen, new Point(leftPad, y), new Point(leftPad + plotWidth, y));

            var val = yMax * fraction;
            var labelText = val >= 100 ? $"{val:F0}" : $"{val:F1}";
            var ft = new FormattedText(labelText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 10, LabelBrush, dpi);
            dc.DrawText(ft, new Point(Math.Max(0, leftPad - ft.Width - 6), y - (ft.Height / 2)));
        }

        // Draw secondary first, then primary on top
        DrawSeries(dc, SecondaryValues, SecondaryStroke, leftPad, topPad, plotWidth, plotHeight, yMax, fillAlpha: 28);
        DrawSeries(dc, PrimaryValues, PrimaryStroke, leftPad, topPad, plotWidth, plotHeight, yMax, fillAlpha: 45);
    }

    private void DrawLegend(DrawingContext dc, Typeface typeface, double dpi, double x, double y)
    {
        var primaryVal = PrimaryValues is { Count: > 0 } pv ? pv[^1] : 0;
        var secondaryVal = SecondaryValues is { Count: > 0 } sv ? sv[^1] : 0;

        var pText = $"{PrimaryLabel}: {primaryVal:F1}{UnitSuffix}";
        var sText = $"{SecondaryLabel}: {secondaryVal:F1}{UnitSuffix}";

        dc.DrawEllipse(PrimaryStroke, null, new Point(x + 4, y + 7), 4, 4);
        var ftP = new FormattedText(pText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, LabelBrush, dpi);
        dc.DrawText(ftP, new Point(x + 12, y));

        var x2 = x + 12 + ftP.Width + 16;
        dc.DrawEllipse(SecondaryStroke, null, new Point(x2 + 4, y + 7), 4, 4);
        var ftS = new FormattedText(sText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 11, LabelBrush, dpi);
        dc.DrawText(ftS, new Point(x2 + 12, y));
    }

    private double ComputeYMax()
    {
        if (!AutoScale)
        {
            return Math.Max(1.0, MaxValue);
        }

        double max = 1.0;
        if (PrimaryValues is not null)
        {
            foreach (var v in PrimaryValues)
            {
                if (double.IsFinite(v) && v > max) max = v;
            }
        }

        if (SecondaryValues is not null)
        {
            foreach (var v in SecondaryValues)
            {
                if (double.IsFinite(v) && v > max) max = v;
            }
        }

        return Math.Ceiling(max * 1.2);
    }

    private static void DrawSeries(
        DrawingContext dc,
        IReadOnlyList<double>? values,
        Brush strokeBrush,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        double yMax,
        byte fillAlpha)
    {
        if (values is null || values.Count < 2)
        {
            return;
        }

        var count = values.Count;
        var stepX = plotWidth / (count - 1);

        var lineGeo = new StreamGeometry();
        var fillGeo = new StreamGeometry();

        using (var lineCtx = lineGeo.Open())
        using (var fillCtx = fillGeo.Open())
        {
            var firstY = MapY(values[0], top, plotHeight, yMax);
            var startPt = new Point(left, firstY);
            lineCtx.BeginFigure(startPt, isFilled: false, isClosed: false);
            fillCtx.BeginFigure(new Point(left, top + plotHeight), isFilled: true, isClosed: true);
            fillCtx.LineTo(startPt, isStroked: false, isSmoothJoin: false);

            for (var i = 1; i < count; i++)
            {
                var pt = new Point(left + (i * stepX), MapY(values[i], top, plotHeight, yMax));
                lineCtx.LineTo(pt, isStroked: true, isSmoothJoin: true);
                fillCtx.LineTo(pt, isStroked: false, isSmoothJoin: true);
            }

            fillCtx.LineTo(new Point(left + plotWidth, top + plotHeight), isStroked: false, isSmoothJoin: false);
        }

        lineGeo.Freeze();
        fillGeo.Freeze();

        var accentColor = strokeBrush is SolidColorBrush scb ? scb.Color : Colors.MediumTurquoise;
        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(fillAlpha, accentColor.R, accentColor.G, accentColor.B),
            Color.FromArgb(4, accentColor.R, accentColor.G, accentColor.B),
            90);
        fillBrush.Freeze();

        var pen = new Pen(strokeBrush, 2.2)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        pen.Freeze();

        dc.DrawGeometry(fillBrush, null, fillGeo);
        dc.DrawGeometry(null, pen, lineGeo);
    }

    private static double MapY(double value, double top, double plotHeight, double yMax)
    {
        var clamped = double.IsFinite(value) ? Math.Clamp(value, 0, yMax) : 0;
        return top + (plotHeight * (1.0 - (clamped / yMax)));
    }
}
