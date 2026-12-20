using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Nexcore.Desktop.Controls;

/// <summary>
/// Lightweight, GPU-friendly telemetry sparkline bound to real sampled values (0..100%).
/// Renders a crisp polyline with a subtle gradient fill, or a dashed baseline when data is unavailable.
/// </summary>
public partial class SparklineControl : UserControl
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IEnumerable), typeof(SparklineControl),
        new PropertyMetadata(null, OnValuesChanged));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(SparklineControl),
        new PropertyMetadata(new SolidColorBrush(Color.FromRgb(0x8B, 0x5C, 0xF6)), OnVisualChanged));

    public IEnumerable? Values
    {
        get => (IEnumerable?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public SparklineControl()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctrl = (SparklineControl)d;
        if (e.OldValue is INotifyCollectionChanged oldObs) oldObs.CollectionChanged -= ctrl.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newObs) newObs.CollectionChanged += ctrl.OnCollectionChanged;
        ctrl.Redraw();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SparklineControl)d).Redraw();

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        PlotCanvas.Children.Clear();
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        var pts = new List<double>();
        if (Values is not null)
        {
            foreach (var item in Values)
            {
                if (item is double dv && double.IsFinite(dv))
                {
                    pts.Add(Math.Clamp(dv, 0.0, 100.0));
                }
            }
        }

        if (pts.Count == 0)
        {
            PlotCanvas.Children.Add(new Line
            {
                X1 = 0, Y1 = h - 4, X2 = w, Y2 = h - 4,
                Stroke = new SolidColorBrush(Color.FromArgb(72, 0x6E, 0x7B, 0x91)),
                StrokeThickness = 1.2,
                StrokeDashArray = [3, 3]
            });
            return;
        }

        if (pts.Count == 1) pts.Add(pts[0]);

        var strokeColor = Stroke is SolidColorBrush scb ? scb.Color : Color.FromRgb(0x8B, 0x5C, 0xF6);
        var linePoints = new PointCollection();
        var areaPoints = new PointCollection { new Point(0, h) };

        double padTop = 4, padBottom = 3;
        double usableH = Math.Max(4, h - padTop - padBottom);
        double stepX = w / (pts.Count - 1);

        for (int i = 0; i < pts.Count; i++)
        {
            double x = i * stepX;
            double y = padTop + usableH * (1.0 - pts[i] / 100.0);
            linePoints.Add(new Point(x, y));
            areaPoints.Add(new Point(x, y));
        }
        areaPoints.Add(new Point(w, h));

        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(62, strokeColor.R, strokeColor.G, strokeColor.B),
            Color.FromArgb(0, strokeColor.R, strokeColor.G, strokeColor.B),
            90);

        PlotCanvas.Children.Add(new Polygon { Points = areaPoints, Fill = fillBrush });
        PlotCanvas.Children.Add(new Polyline
        {
            Points = linePoints,
            Stroke = Stroke,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round
        });
    }
}
