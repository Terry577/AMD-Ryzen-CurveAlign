// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;

namespace CurveAlign.App.Views;

public sealed class TuningCheckupSparkline : FrameworkElement
{
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(
            nameof(ItemsSource),
            typeof(IEnumerable<double>),
            typeof(TuningCheckupSparkline),
            new FrameworkPropertyMetadata(null, ItemsSourceChanged));

    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(
            nameof(Stroke),
            typeof(Brush),
            typeof(TuningCheckupSparkline),
            new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReferenceItemsSourceProperty =
        DependencyProperty.Register(
            nameof(ReferenceItemsSource),
            typeof(IEnumerable<double>),
            typeof(TuningCheckupSparkline),
            new FrameworkPropertyMetadata(null, ItemsSourceChanged));

    public static readonly DependencyProperty ReferenceStrokeProperty =
        DependencyProperty.Register(
            nameof(ReferenceStroke),
            typeof(Brush),
            typeof(TuningCheckupSparkline),
            new FrameworkPropertyMetadata(Brushes.DarkGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<double>? ItemsSource
    {
        get => (IEnumerable<double>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public IEnumerable<double>? ReferenceItemsSource
    {
        get => (IEnumerable<double>?)GetValue(ReferenceItemsSourceProperty);
        set => SetValue(ReferenceItemsSourceProperty, value);
    }

    public Brush ReferenceStroke
    {
        get => (Brush)GetValue(ReferenceStrokeProperty);
        set => SetValue(ReferenceStrokeProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var points = ItemsSource?.Where(double.IsFinite).ToArray() ?? [];
        var reference = ReferenceItemsSource?.Where(double.IsFinite).ToArray() ?? [];
        if (points.Length < 2 || ActualWidth <= 1 || ActualHeight <= 1)
            return;
        var scale = points.Concat(reference).ToArray();
        var minimum = scale.Min();
        var maximum = scale.Max();
        var range = Math.Max(0.000001d, maximum - minimum);
        // History points are fixed five-second slots. Use one shared time axis
        // whenever a reference line is present so a 200-second run ends at one
        // third of a 600-second comparison instead of both being stretched to
        // the full width. Live single-line cards retain their own full-width axis.
        var timeSlotCount = reference.Length >= 2
            ? Math.Max(points.Length, reference.Length)
            : points.Length;
        if (reference.Length >= 2)
        {
            drawingContext.DrawGeometry(
                null,
                new Pen(ReferenceStroke, 1.5),
                CreateGeometry(reference, minimum, range, timeSlotCount));
        }
        drawingContext.DrawGeometry(
            null,
            new Pen(Stroke, 1.8),
            CreateGeometry(points, minimum, range, timeSlotCount));
    }

    private StreamGeometry CreateGeometry(
        double[] points,
        double minimum,
        double range,
        int timeSlotCount)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var index = 0; index < points.Length; index++)
            {
                var x = (index + 1d) * ActualWidth / timeSlotCount;
                var y = ActualHeight - (points[index] - minimum) / range * (ActualHeight - 4) - 2;
                if (index == 0)
                    context.BeginFigure(new Point(x, y), false, false);
                else
                    context.LineTo(new Point(x, y), true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static void ItemsSourceChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs eventArgs)
    {
        var control = (TuningCheckupSparkline)dependencyObject;
        if (eventArgs.OldValue is INotifyCollectionChanged oldCollection)
            oldCollection.CollectionChanged -= control.CollectionChanged;
        if (eventArgs.NewValue is INotifyCollectionChanged newCollection)
            newCollection.CollectionChanged += control.CollectionChanged;
        control.InvalidateVisual();
    }

    private void CollectionChanged(object? sender, NotifyCollectionChangedEventArgs eventArgs) =>
        InvalidateVisual();
}
