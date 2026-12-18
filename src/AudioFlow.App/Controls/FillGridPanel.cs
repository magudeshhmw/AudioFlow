using System.Windows;
using System.Windows.Controls;

namespace AudioFlow.App.Controls;

/// <summary>
/// Lays cards out in even columns that exactly fill the available width, so every row lines up with the
/// page's left and right edges. Columns = as many as fit at <see cref="MinItemWidth"/>; each card then
/// gets an equal share of the width. Rows take the height of their tallest card.
/// </summary>
public sealed class FillGridPanel : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(FillGridPanel),
        new FrameworkPropertyMetadata(240.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(nameof(Gap), typeof(double), typeof(FillGridPanel),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxColumnsProperty = DependencyProperty.Register(nameof(MaxColumns), typeof(int), typeof(FillGridPanel),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }
    /// <summary>0 = no limit.</summary>
    public int MaxColumns { get => (int)GetValue(MaxColumnsProperty); set => SetValue(MaxColumnsProperty, value); }

    private int _cols = 1;
    private double _itemW;
    private double[] _rowH = [];

    private int Columns(double width)
    {
        if (double.IsInfinity(width) || width <= 0) return Math.Max(1, Math.Min(InternalChildren.Count, MaxColumns > 0 ? MaxColumns : 3));
        int c = (int)Math.Floor((width + Gap) / (MinItemWidth + Gap));
        if (MaxColumns > 0) c = Math.Min(c, MaxColumns);
        return Math.Max(1, c);
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? (MinItemWidth + Gap) * 3 - Gap : available.Width;
        _cols = Columns(available.Width);
        _itemW = Math.Max(0, (width - Gap * (_cols - 1)) / _cols);
        int n = InternalChildren.Count, rows = (n + _cols - 1) / _cols;
        _rowH = new double[rows];
        for (int i = 0; i < n; i++)
        {
            var ch = InternalChildren[i];
            ch.Measure(new Size(_itemW, double.PositiveInfinity));
            int r = i / _cols;
            _rowH[r] = Math.Max(_rowH[r], ch.DesiredSize.Height);
        }
        double h = _rowH.Sum() + Gap * Math.Max(0, rows - 1);
        return new Size(width, h);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _itemW = Math.Max(0, (final.Width - Gap * (_cols - 1)) / _cols);
        double y = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int r = i / _cols, c = i % _cols;
            if (c == 0 && r > 0) y += _rowH[r - 1] + Gap;
            InternalChildren[i].Arrange(new Rect(c * (_itemW + Gap), y, _itemW, _rowH[r]));
        }
        return final;
    }
}
