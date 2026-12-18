// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CurveAlign.Infrastructure.Persistence;

namespace CurveAlign.App.Views;

internal sealed class DeviceTuningCurvePointEventArgs(
    DeviceTuningCurveSeries series,
    DeviceTuningCurvePoint point) : EventArgs
{
    public DeviceTuningCurveSeries Series { get; } = series;
    public DeviceTuningCurvePoint Point { get; } = point;
}

internal sealed class DeviceTuningCurveChart : FrameworkElement
{
    private const double MarkerMergeDistance = 8;
    private static readonly Brush GridBrush = FrozenBrush("#E3EAF4");
    private static readonly Brush AxisBrush = FrozenBrush("#7C8DA8");
    private static readonly Brush LabelBrush = FrozenBrush("#526580");
    private static readonly Brush ZeroBrush = FrozenBrush("#2563EB");
    private static readonly Brush AlignedBrush = FrozenBrush("#EA542D");
    private static readonly Brush AlignedMinus8Brush = FrozenBrush("#C94C82");
    private static readonly Typeface Typeface = new(
        new FontFamily("Segoe UI, Microsoft YaHei UI"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);
    private readonly List<MarkerHitTarget> _hitTargets = [];

    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(
            nameof(Data),
            typeof(DeviceTuningCurveResolution),
            typeof(DeviceTuningCurveChart),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedSeriesProperty =
        DependencyProperty.Register(
            nameof(SelectedSeries),
            typeof(DeviceTuningCurveSeries),
            typeof(DeviceTuningCurveChart),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedPointProperty =
        DependencyProperty.Register(
            nameof(SelectedPoint),
            typeof(DeviceTuningCurvePoint),
            typeof(DeviceTuningCurveChart),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty VoltageAxisTitleProperty =
        DependencyProperty.Register(
            nameof(VoltageAxisTitle),
            typeof(string),
            typeof(DeviceTuningCurveChart),
            new FrameworkPropertyMetadata(
                "Measured voltage (V)",
                FrameworkPropertyMetadataOptions.AffectsRender));

    public DeviceTuningCurveResolution? Data
    {
        get => (DeviceTuningCurveResolution?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public DeviceTuningCurveSeries? SelectedSeries
    {
        get => (DeviceTuningCurveSeries?)GetValue(SelectedSeriesProperty);
        set => SetValue(SelectedSeriesProperty, value);
    }

    public DeviceTuningCurvePoint? SelectedPoint
    {
        get => (DeviceTuningCurvePoint?)GetValue(SelectedPointProperty);
        set => SetValue(SelectedPointProperty, value);
    }

    public string VoltageAxisTitle
    {
        get => (string)GetValue(VoltageAxisTitleProperty);
        set => SetValue(VoltageAxisTitleProperty, value);
    }

    public event EventHandler<DeviceTuningCurvePointEventArgs>? PointSelected;

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        _hitTargets.Clear();
        drawingContext.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        var curveSet = Data?.CurveSet;
        if (Data is null || curveSet is null || ActualWidth < 280 || ActualHeight < 210)
            return;

        var plot = new Rect(
            72,
            26,
            Math.Max(1, ActualWidth - 98),
            Math.Max(1, ActualHeight - 88));
        var allSeries = Series(curveSet).ToArray();
        var values = allSeries
            .SelectMany(series => series.Series.Points)
            .Select(point => point.RepresentativeMicrovolts / 1_000_000d)
            .ToArray();
        var minimum = values.Min();
        var maximum = values.Max();
        var padding = Math.Max(0.005, (maximum - minimum) * 0.08);
        minimum = Math.Max(0, minimum - padding);
        maximum += padding;
        if (maximum - minimum < 0.01)
        {
            minimum = Math.Max(0, minimum - 0.005);
            maximum += 0.005;
        }

        DrawAxes(drawingContext, plot, minimum, maximum);
        foreach (var series in allSeries.OrderBy(series => series.Priority))
            DrawPolyline(drawingContext, series, plot, minimum, maximum);
        DrawMergedMarkers(drawingContext, allSeries, plot, minimum, maximum);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var location = e.GetPosition(this);
        var target = _hitTargets
            .Where(hit => (hit.Location - location).Length <= 9)
            .OrderBy(hit => (hit.Location - location).LengthSquared)
            .ThenByDescending(hit => hit.Series.Priority)
            .FirstOrDefault();
        if (target is null)
            return;
        Focus();
        PointSelected?.Invoke(
            this,
            new DeviceTuningCurvePointEventArgs(
                target.Series.Series,
                target.Point));
        e.Handled = true;
    }

    private void DrawAxes(
        DrawingContext drawingContext,
        Rect plot,
        double minimum,
        double maximum)
    {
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

        for (var index = 0; index < Data!.PointsPerCurve; index++)
        {
            var x = plot.Left +
                    plot.Width * index / Math.Max(1, Data.PointsPerCurve - 1);
            drawingContext.DrawLine(
                new Pen(index == 0 ? AxisBrush : GridBrush, 1),
                new Point(x, plot.Top),
                new Point(x, plot.Bottom));
            if (index % 2 == 0 || index == Data.PointsPerCurve - 1)
            {
                DrawText(
                    drawingContext,
                    (Data.FmaxStartMhz + index * Data.FmaxStepMhz)
                    .ToString(CultureInfo.CurrentCulture),
                    new Point(x, plot.Bottom + 8),
                    11,
                    TextAlignment.Center,
                    verticalCenter: false);
            }
        }

        DrawText(
            drawingContext,
            VoltageAxisTitle,
            new Point(plot.Left, 4),
            12,
            TextAlignment.Left,
            verticalCenter: false,
            FontWeights.SemiBold);
        DrawText(
            drawingContext,
            "FMax (MHz)",
            new Point(plot.Left + plot.Width / 2, ActualHeight - 21),
            12,
            TextAlignment.Center,
            verticalCenter: false,
            FontWeights.SemiBold);
    }

    private static IEnumerable<ChartSeries> Series(DeviceTuningCurveSet curveSet)
    {
        yield return new ChartSeries(curveSet.ZeroOffset, ZeroBrush, 0, false, false);
        yield return new ChartSeries(curveSet.Aligned, AlignedBrush, 1, true, true);
        yield return new ChartSeries(
            curveSet.AlignedMinus8,
            AlignedMinus8Brush,
            2,
            false,
            false);
    }

    private static void DrawPolyline(
        DrawingContext drawingContext,
        ChartSeries series,
        Rect plot,
        double minimum,
        double maximum)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var index = 0; index < series.Series.Points.Count; index++)
            {
                var point = ChartPoint(
                    series.Series.Points[index],
                    index,
                    series.Series.Points.Count,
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
        var pen = new Pen(series.Brush, 2.5);
        if (series.Dashed)
            pen.DashStyle = new DashStyle([5d, 3d], 0);
        pen.Freeze();
        drawingContext.DrawGeometry(null, pen, geometry);
    }

    private void DrawMergedMarkers(
        DrawingContext drawingContext,
        IReadOnlyList<ChartSeries> allSeries,
        Rect plot,
        double minimum,
        double maximum)
    {
        for (var pointIndex = 0; pointIndex < Data!.PointsPerCurve; pointIndex++)
        {
            var candidates = allSeries.Select(series => new MarkerCandidate(
                    series,
                    series.Series.Points[pointIndex],
                    ChartPoint(
                        series.Series.Points[pointIndex],
                        pointIndex,
                        Data.PointsPerCurve,
                        plot,
                        minimum,
                        maximum)))
                .ToArray();
            foreach (var component in ConnectedComponents(candidates))
            {
                var winner = component
                    .OrderByDescending(candidate => candidate.Series.Priority)
                    .First();
                var isSelected = ReferenceEquals(SelectedSeries, winner.Series.Series) &&
                                 ReferenceEquals(SelectedPoint, winner.Point);
                if (isSelected)
                {
                    drawingContext.DrawEllipse(
                        null,
                        new Pen(FrozenBrush("#17243A"), 2),
                        winner.Location,
                        7.5,
                        7.5);
                }
                drawingContext.DrawEllipse(
                    winner.Series.Hollow ? Brushes.White : winner.Series.Brush,
                    new Pen(winner.Series.Brush, winner.Series.Hollow ? 2 : 1.2),
                    winner.Location,
                    4.5,
                    4.5);
                _hitTargets.Add(new MarkerHitTarget(
                    winner.Series,
                    winner.Point,
                    winner.Location));
            }
        }
    }

    private static IEnumerable<IReadOnlyList<MarkerCandidate>> ConnectedComponents(
        IReadOnlyList<MarkerCandidate> candidates)
    {
        var visited = new bool[candidates.Count];
        for (var start = 0; start < candidates.Count; start++)
        {
            if (visited[start])
                continue;
            var component = new List<MarkerCandidate>();
            var pending = new Queue<int>();
            pending.Enqueue(start);
            visited[start] = true;
            while (pending.TryDequeue(out var current))
            {
                component.Add(candidates[current]);
                for (var next = 0; next < candidates.Count; next++)
                {
                    if (!visited[next] &&
                        (candidates[current].Location - candidates[next].Location).Length <=
                        MarkerMergeDistance)
                    {
                        visited[next] = true;
                        pending.Enqueue(next);
                    }
                }
            }
            yield return component;
        }
    }

    private static Point ChartPoint(
        DeviceTuningCurvePoint point,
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

    private sealed record ChartSeries(
        DeviceTuningCurveSeries Series,
        Brush Brush,
        int Priority,
        bool Dashed,
        bool Hollow);

    private sealed record MarkerCandidate(
        ChartSeries Series,
        DeviceTuningCurvePoint Point,
        Point Location);

    private sealed record MarkerHitTarget(
        ChartSeries Series,
        DeviceTuningCurvePoint Point,
        Point Location);
}
