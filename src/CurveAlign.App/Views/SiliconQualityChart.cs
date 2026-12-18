// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CurveAlign.Infrastructure.Persistence;

namespace CurveAlign.App.Views;

internal sealed class SiliconQualityChart : FrameworkElement
{
    private static readonly Brush GridBrush = FrozenBrush("#E3EAF4");
    private static readonly Brush AxisBrush = FrozenBrush("#7C8DA8");
    private static readonly Brush LabelBrush = FrozenBrush("#526580");
    private static readonly Brush BestBrush = FrozenBrush("#16A34A");
    private static readonly Brush WorstBrush = FrozenBrush("#DC2626");
    private static readonly Brush ReferenceBrush = FrozenBrush("#8549C9");
    private static readonly Brush CurrentBrush = FrozenBrush("#2563EB");
    private static readonly Typeface Typeface = new(
        new FontFamily("Segoe UI, Microsoft YaHei UI"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(
            nameof(Data),
            typeof(SiliconQualityCurveResolution),
            typeof(SiliconQualityChart),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty VoltageAxisTitleProperty =
        DependencyProperty.Register(
            nameof(VoltageAxisTitle),
            typeof(string),
            typeof(SiliconQualityChart),
            new FrameworkPropertyMetadata(
                "Measured voltage (V)",
                FrameworkPropertyMetadataOptions.AffectsRender));

    public SiliconQualityCurveResolution? Data
    {
        get => (SiliconQualityCurveResolution?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public string VoltageAxisTitle
    {
        get => (string)GetValue(VoltageAxisTitleProperty);
        set => SetValue(VoltageAxisTitleProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        drawingContext.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        if (Data is null || ActualWidth < 240 || ActualHeight < 180)
            return;

        var plot = new Rect(
            72,
            34,
            Math.Max(1, ActualWidth - 98),
            Math.Max(1, ActualHeight - 98));
        var values = Series(Data)
            .SelectMany(series => series.Points)
            .Select(point => point.RepresentativeMicrovolts / 1_000_000d)
            .ToArray();
        var minimum = values.Length == 0 ? 1.0 : values.Min();
        var maximum = values.Length == 0 ? 1.4 : values.Max();
        var padding = Math.Max(0.005, (maximum - minimum) * 0.08);
        minimum = Math.Max(0, minimum - padding);
        maximum += padding;
        if (maximum - minimum < 0.01)
        {
            minimum = Math.Max(0, minimum - 0.005);
            maximum += 0.005;
        }

        const int yIntervals = 6;
        for (var index = 0; index <= yIntervals; index++)
        {
            var y = plot.Top + plot.Height * index / yIntervals;
            drawingContext.DrawLine(
                new Pen(index == yIntervals ? AxisBrush : GridBrush, 1),
                new Point(plot.Left, y),
                new Point(plot.Right, y));
            var voltage = maximum - (maximum - minimum) * index / yIntervals;
            DrawText(
                drawingContext,
                voltage.ToString("F4", CultureInfo.CurrentCulture),
                new Point(plot.Left - 8, y),
                11,
                TextAlignment.Right,
                verticalCenter: true);
        }

        var start = Data.FmaxStartMhz;
        var step = Data.FmaxStepMhz;
        var points = Data.PointsPerCurve;
        for (var index = 0; index < points; index++)
        {
            var x = plot.Left + plot.Width * index / Math.Max(1, points - 1);
            drawingContext.DrawLine(
                new Pen(index == 0 ? AxisBrush : GridBrush, 1),
                new Point(x, plot.Top),
                new Point(x, plot.Bottom));
            if (index % 2 == 0 || index == points - 1)
            {
                DrawText(
                    drawingContext,
                    (start + index * step).ToString(CultureInfo.CurrentCulture),
                    new Point(x, plot.Bottom + 9),
                    11,
                    TextAlignment.Center,
                    verticalCenter: false);
            }
        }

        DrawText(
            drawingContext,
            VoltageAxisTitle,
            new Point(plot.Left, 5),
            12,
            TextAlignment.Left,
            verticalCenter: false,
            FontWeights.SemiBold);
        DrawText(
            drawingContext,
            "FMax (MHz)",
            new Point(plot.Left + plot.Width / 2, ActualHeight - 23),
            12,
            TextAlignment.Center,
            verticalCenter: false,
            FontWeights.SemiBold);

        DrawSeries(drawingContext, Data?.Worst, WorstBrush, plot, minimum, maximum);
        DrawSeries(drawingContext, Data?.Best, BestBrush, plot, minimum, maximum);
        DrawSeries(drawingContext, Data?.Current, CurrentBrush, plot, minimum, maximum);
        DrawSeries(drawingContext, Data?.Reference, ReferenceBrush, plot, minimum, maximum);
    }

    private static IEnumerable<SiliconQualityCurveSeries> Series(
        SiliconQualityCurveResolution? data)
    {
        if (data?.Best is not null)
            yield return data.Best;
        if (data?.Worst is not null)
            yield return data.Worst;
        if (data?.Current is not null)
            yield return data.Current;
        if (data?.Reference is not null)
            yield return data.Reference;
    }

    private static void DrawSeries(
        DrawingContext drawingContext,
        SiliconQualityCurveSeries? series,
        Brush brush,
        Rect plot,
        double minimum,
        double maximum)
    {
        if (series is null || series.Points.Count < 2)
            return;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var index = 0; index < series.Points.Count; index++)
            {
                var point = ChartPoint(
                    series.Points[index],
                    index,
                    series.Points.Count,
                    plot,
                    minimum,
                    maximum);
                if (index == 0)
                    context.BeginFigure(point, isFilled: false, isClosed: false);
                else
                    context.LineTo(point, isStroked: true, isSmoothJoin: true);
            }
        }
        geometry.Freeze();
        drawingContext.DrawGeometry(null, new Pen(brush, 2.5), geometry);
        for (var index = 0; index < series.Points.Count; index++)
        {
            drawingContext.DrawEllipse(
                brush,
                new Pen(Brushes.White, 1.2),
                ChartPoint(
                    series.Points[index],
                    index,
                    series.Points.Count,
                    plot,
                    minimum,
                    maximum),
                4,
                4);
        }
    }

    private static Point ChartPoint(
        SiliconQualityCurvePoint point,
        int index,
        int count,
        Rect plot,
        double minimum,
        double maximum)
    {
        var voltage = point.RepresentativeMicrovolts / 1_000_000d;
        return new Point(
            plot.Left + plot.Width * index / Math.Max(1, count - 1),
            plot.Bottom - plot.Height * (voltage - minimum) / (maximum - minimum));
    }

    private void DrawText(
        DrawingContext drawingContext,
        string text,
        Point anchor,
        double fontSize,
        TextAlignment alignment,
        bool verticalCenter,
        FontWeight? fontWeight = null)
    {
        var typeface = fontWeight is null
            ? Typeface
            : new Typeface(
                Typeface.FontFamily,
                Typeface.Style,
                fontWeight.Value,
                Typeface.Stretch);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            LabelBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = alignment,
        };
        drawingContext.DrawText(
            formatted,
            new Point(
                anchor.X,
                verticalCenter ? anchor.Y - formatted.Height / 2 : anchor.Y));
    }

    private static SolidColorBrush FrozenBrush(string value)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        brush.Freeze();
        return brush;
    }
}
