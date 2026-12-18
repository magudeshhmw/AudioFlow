using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using AudioFlow.App.ViewModels;

namespace AudioFlow.App.Controls;

/// <summary>
/// Lightweight "one source → N outputs" visualisation drawn in OnRender (no per-frame element churn).
/// Line intensity follows each output's live level meter; colour follows its status.
/// </summary>
public sealed class RoutingDiagram : FrameworkElement
{
    public static readonly DependencyProperty OutputsProperty = DependencyProperty.Register(
        nameof(Outputs), typeof(IEnumerable), typeof(RoutingDiagram), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SourceNameProperty = DependencyProperty.Register(
        nameof(SourceName), typeof(string), typeof(RoutingDiagram), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(RoutingDiagram), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SourceLevelProperty = DependencyProperty.Register(
        nameof(SourceLevel), typeof(double), typeof(RoutingDiagram), new FrameworkPropertyMetadata(0.0));

    public IEnumerable? Outputs { get => (IEnumerable?)GetValue(OutputsProperty); set => SetValue(OutputsProperty, value); }
    public string SourceName { get => (string)GetValue(SourceNameProperty); set => SetValue(SourceNameProperty, value); }
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public double SourceLevel { get => (double)GetValue(SourceLevelProperty); set => SetValue(SourceLevelProperty, value); }

    private readonly DispatcherTimer _timer;
    private const double RowHeight = 46;

    public RoutingDiagram()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(66) };
        int n = 0;
        // Live at 15 fps while playing; a slow 2 fps refresh otherwise so status changes still show.
        _timer.Tick += (_, _) => { if (IsVisible && (IsActive || ++n % 8 == 0)) InvalidateVisual(); };
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != OutputsProperty) return;
        if (e.OldValue is System.Collections.Specialized.INotifyCollectionChanged o) o.CollectionChanged -= OnItemsChanged;
        if (e.NewValue is System.Collections.Specialized.INotifyCollectionChanged nw) nw.CollectionChanged += OnItemsChanged;
    }

    private void OnItemsChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        InvalidateMeasure();
        InvalidateVisual();
    }

    private List<OutputViewModel> Items => Outputs?.OfType<OutputViewModel>().ToList() ?? new();

    protected override Size MeasureOverride(Size available)
    {
        int n = Math.Max(1, Items.Count);
        return new Size(double.IsInfinity(available.Width) ? 600 : available.Width, Math.Max(150, n * RowHeight + 24));
    }

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    protected override void OnRender(DrawingContext dc)
    {
        var items = Items;
        double w = ActualWidth, h = ActualHeight;
        var accent = Res("Accent", Brushes.SlateBlue);
        var line = Res("DiagramLine", Brushes.LightGray);
        var text = Res("TextPrimary", Brushes.Black);
        var sub = Res("TextSecondary", Brushes.Gray);
        var good = Res("Good", Brushes.Green);
        var warn = Res("Warn", Brushes.Orange);
        var bad = Res("Bad", Brushes.Red);
        var card = Res("CardBackground", Brushes.White);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var faceReg = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        // Source node
        double sx = 70, sy = h / 2, sr = 26;
        double level = IsActive ? SourceLevel : 0;
        if (level > 0.02)
            dc.DrawEllipse(null, new Pen(accent, 2) { Brush = WithOpacity(accent, 0.25 + 0.5 * level) }, new Point(sx, sy), sr + 4 + 8 * level, sr + 4 + 8 * level);
        dc.DrawEllipse(IsActive ? accent : line, null, new Point(sx, sy), sr, sr);
        var glyph = new FormattedText("\uE7F5", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 20, Brushes.White, dpi);
        dc.DrawText(glyph, new Point(sx - glyph.Width / 2, sy - glyph.Height / 2));
        var srcLabel = new FormattedText(Trim(SourceName, 22), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 12, text, dpi)
        { TextAlignment = TextAlignment.Center, MaxTextWidth = 140 };
        dc.DrawText(srcLabel, new Point(sx - 70, sy + sr + 8));

        if (items.Count == 0)
        {
            var hint = new FormattedText("Add audio devices to see where your sound goes", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, faceReg, 13, sub, dpi);
            dc.DrawText(hint, new Point(sx + 70, sy - hint.Height / 2));
            return;
        }

        double nodeX = Math.Max(sx + 160, w * 0.58);
        double top = (h - items.Count * RowHeight) / 2 + RowHeight / 2;
        for (int i = 0; i < items.Count; i++)
        {
            var o = items[i];
            double y = top + i * RowHeight;
            bool playing = o.IsPlaying && IsActive;
            Brush stroke = playing ? accent : line;
            double thickness = playing ? 2 + 3 * o.Meter : 1.5;
            var pen = new Pen(playing ? WithOpacity(accent, 0.45 + 0.55 * o.Meter) : stroke, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (!playing) pen.DashStyle = new DashStyle(new double[] { 2, 3 }, 0);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(sx + sr, sy), false, false);
                double mid = (sx + sr + nodeX) / 2;
                ctx.BezierTo(new Point(mid, sy), new Point(mid, y), new Point(nodeX - 9, y), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);

            Brush dot = o.StatusLevel switch { "Good" => good, "Warn" => warn, "Bad" => bad, "Busy" => accent, _ => line };
            dc.DrawEllipse(card, new Pen(dot, 2.5), new Point(nodeX, y), 8, 8);
            if (playing) dc.DrawEllipse(dot, null, new Point(nodeX, y), 4, 4);

            var name = new FormattedText(Trim(o.Name, 30), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, 13, text, dpi);
            dc.DrawText(name, new Point(nodeX + 18, y - 16));
            string info = o.Muted ? "Muted" : o.IsPlaying ? $"{o.VolumeText} · {o.StatusText}" : o.StatusText;
            var st = new FormattedText(info, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, faceReg, 11.5, sub, dpi);
            dc.DrawText(st, new Point(nodeX + 18, y + 1));
        }
    }

    private static Brush WithOpacity(Brush b, double o)
    {
        var c = b.Clone();
        c.Opacity = Math.Clamp(o, 0, 1);
        c.Freeze();
        return c;
    }

    private static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}
