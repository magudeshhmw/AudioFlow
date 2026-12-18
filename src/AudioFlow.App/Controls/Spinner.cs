using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AudioFlow.App.Controls;

/// <summary>
/// A small rotating arc that shows something is in progress. It only spins while it is visible, and holds still
/// when Windows animations are turned off (Settings › Accessibility › Visual effects).
/// </summary>
public sealed class Spinner : FrameworkElement
{
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Spinner),
        new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(nameof(Thickness), typeof(double), typeof(Spinner),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    private readonly RotateTransform _rotate = new();

    public Spinner()
    {
        Width = Height = 16;
        RenderTransform = _rotate;
        RenderTransformOrigin = new Point(0.5, 0.5);
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => Update();
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => _rotate.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    private void Update()
    {
        if (IsVisible && SystemParameters.ClientAreaAnimation)
            _rotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(0.9))) { RepeatBehavior = RepeatBehavior.Forever });
        else
            _rotate.BeginAnimation(RotateTransform.AngleProperty, null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double t = Thickness, w = ActualWidth, h = ActualHeight;
        double r = Math.Max(1, Math.Min(w, h) / 2 - t / 2);
        var c = new Point(w / 2, h / 2);
        // faint full ring + a 100° bright arc
        var track = Stroke.CloneCurrentValue(); track.Opacity = 0.2;
        dc.DrawEllipse(null, new Pen(track, t), c, r, r);
        var start = new Point(c.X, c.Y - r);
        double a = 100 * Math.PI / 180;
        var end = new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, new Pen(Stroke, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
    }
}
