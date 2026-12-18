using System.Windows;
using System.Windows.Input;

namespace AudioFlow.App.Views;

/// <summary>Small always-on-top card at the bottom-right: play/stop, master, mute all, and each device.</summary>
public partial class MiniWindow : Window
{
    public event Action? OpenFullRequested;

    public MiniWindow(object viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        TitleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) => PlaceBottomRight();
        SizeChanged += (_, e) => { if (!_moved && e.HeightChanged) PlaceBottomRight(); };
        LocationChanged += (_, _) => { if (IsLoaded && !_placing) _moved = true; };
    }

    private bool _moved, _placing;
    private void PlaceBottomRight()
    {
        _placing = true;
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth - 4;
        Top = wa.Bottom - ActualHeight - 4;
        _placing = false;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Hide();
    private void OnOpenFull(object sender, RoutedEventArgs e) { Hide(); OpenFullRequested?.Invoke(); }
}
