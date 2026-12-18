using System.Windows;
using System.Windows.Controls;

namespace AudioFlow.App.Controls;

/// <summary>
/// Makes a Border a true capsule: corner radius = half its height. WPF draws an oversized radius such as 999
/// as a stretched egg shape, so pills must be sized to their actual height.
/// </summary>
public static class Pill
{
    public static readonly DependencyProperty RoundProperty = DependencyProperty.RegisterAttached("Round", typeof(bool), typeof(Pill),
        new PropertyMetadata(false, OnChanged));
    public static bool GetRound(DependencyObject o) => (bool)o.GetValue(RoundProperty);
    public static void SetRound(DependencyObject o, bool v) => o.SetValue(RoundProperty, v);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Border b) return;
        b.SizeChanged -= OnSize;
        if ((bool)e.NewValue) { b.SizeChanged += OnSize; Apply(b); }
    }

    private static void OnSize(object sender, SizeChangedEventArgs e) => Apply((Border)sender);

    private static void Apply(Border b)
    {
        double r = Math.Max(0, Math.Min(b.ActualHeight, b.ActualWidth) / 2);
        if (r > 0 && b.CornerRadius.TopLeft != r) b.CornerRadius = new CornerRadius(r);
    }
}
