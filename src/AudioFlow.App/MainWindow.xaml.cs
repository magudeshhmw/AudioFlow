using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AudioFlow.App.ViewModels;

namespace AudioFlow.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _toastTimer;
    private bool _forceClose;

    public event Action? CloseRequested;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.PropertyChanged += OnVmChanged;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Fade(Toast, 0); };
        StateChanged += (_, _) => _vm.SetWindowVisible(WindowState != WindowState.Minimized);
        Loaded += (_, _) => ApplyPage();
    }

    private static readonly Dictionary<string, (string Title, string Subtitle)> Titles = new()
    {
        ["Home"] = ("", ""),
        ["Devices"] = ("All Devices", "Every speaker and headphone that plays your sound"),
        ["DeviceDetails"] = ("Device Details", "Volume, delay and status for one device"),
        ["Routing"] = ("Audio Routing", "Choose where your sound comes from and where it goes"),
        ["Media"] = ("Media Center", "Control what's playing on this PC"),
        ["Equalizer"] = ("Equalizer", "Shape the sound on your AudioFlow devices"),
        ["Scenes"] = ("Scenes", "Your favourite setups, one click away"),
        ["Sync"] = ("Sync Center", "Your phone and this PC, together"),
        ["Settings"] = ("Settings", "Choose how AudioFlow starts, remembers and plays"),
        ["Diagnostics"] = ("Diagnostics", "What AudioFlow measures and notices"),
        ["About"] = ("About", "Version, privacy and help"),
    };

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.Page)) return;
        ApplyPage();
    }

    private void ApplyPage()
    {
        var (title, sub) = Titles.TryGetValue(_vm.Page, out var t) ? t : (_vm.Page, "");
        PageTitle.Text = title;
        PageTitle.Visibility = title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PageSubtitle.Text = sub;
        PageSubtitle.Visibility = sub.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        string navPage = _vm.Page == "DeviceDetails" ? "Devices" : _vm.Page;
        foreach (var rb in NavPanel.Children.OfType<System.Windows.Controls.RadioButton>())
            if (rb.CommandParameter as string == navPage) { rb.IsChecked = true; PageIcon.Text = rb.Tag as string ?? ""; }
        PageIconTile.Visibility = title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PageScroller.ScrollToTop();
    }

    // Checked fires for mouse, keyboard (arrow keys) and UI Automation selection alike.
    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (_vm == null || sender is not System.Windows.Controls.RadioButton { CommandParameter: string page }) return;
        if (page == "Devices" && _vm.Page == "DeviceDetails") return; // keep the details page while its nav item lights up
        _vm.Page = page;
    }

    private void OnOverlayClick(object sender, MouseButtonEventArgs e) => _vm.IsAddPanelOpen = false;

    public void ShowToast(string title, string text)
    {
        ToastTitle.Text = title;
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        Fade(Toast, 1);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private static void Fade(UIElement el, double to)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(180)) { EasingFunction = new QuadraticEase() };
        if (to == 0) a.Completed += (_, _) => el.Visibility = Visibility.Collapsed;
        el.BeginAnimation(OpacityProperty, a);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose)
        {
            e.Cancel = true;
            CloseRequested?.Invoke();
        }
        base.OnClosing(e);
    }

    public void ForceClose()
    {
        _forceClose = true;
        Close();
    }
}
