using System.Windows;
using System.Windows.Threading;
using AudioFlow.App.Services;
using AudioFlow.App.ViewModels;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Settings;

namespace AudioFlow.App;

public partial class App : Application
{
    private const string MutexName = "AudioFlow.SingleInstance.{6C1E7F3B-5B8A-4C51-9E1D-2F8C3A9B7D10}";
    private const string ActivateEventName = "AudioFlow.Activate.{6C1E7F3B-5B8A-4C51-9E1D-2F8C3A9B7D10}";
    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private MainViewModel? _vm;
    private TrayService? _tray;
    private MainWindow? _window;
    private bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains("--uninstall"))
        {
            UninstallService.Run();
            Shutdown();
            return;
        }

        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // Another instance owns the audio engine: ask it to show its window and quit.
            try { EventWaitHandle.OpenExisting(ActivateEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        var t = new Thread(() =>
        {
            while (_activateEvent.WaitOne()) Dispatcher.BeginInvoke(ShowWindow);
        }) { IsBackground = true, Name = "AudioFlow activation listener" };
        t.Start();

        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Unhandled", a.ExceptionObject as Exception);

        var settings = SettingsStore.Load();
        ThemeService.Apply(settings.Theme);
        bool atStartup = e.Args.Contains("--startup");

        _vm = new MainViewModel(settings);
        _window = new MainWindow(_vm);
        _window.CloseRequested += OnWindowCloseRequested;

        _tray = new TrayService();
        _tray.OpenRequested += ShowWindow;
        _tray.ExitRequested += ExitApp;
        _vm.QuitRequested += ExitApp;
        _vm.MiniRequested += ShowMini;
        _tray.MiniRequested += ShowMini;
        _tray.TogglePlaybackRequested += async () => await _vm.TogglePlaybackFromTrayAsync();
        _vm.PlaybackChanged += (playing, status) => _tray.SetPlaying(playing, status);
        _vm.Notice += (title, text) =>
        {
            if (_window.IsVisible) _window.ShowToast(title, text); else _tray.ShowNotice(title, text);
        };

        if (!(atStartup && settings.StartMinimized)) _window.Show();
        await _vm.InitializeAsync(atStartup);
    }

    private Views.MiniWindow? _mini;
    /// <summary>The mini player: small card at the bottom-right; the main window is tucked away meanwhile.</summary>
    private void ShowMini()
    {
        if (_vm == null) return;
        if (_mini == null)
        {
            _mini = new Views.MiniWindow(_vm);
            _mini.OpenFullRequested += ShowWindow;
        }
        if (_window?.IsVisible == true) { _window.Hide(); _vm.SetWindowVisible(false); }
        _mini.Show();
        _mini.Activate();
    }

    private void ShowWindow()
    {
        _mini?.Hide();
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _vm?.SetWindowVisible(true);
    }

    private void OnWindowCloseRequested()
    {
        if (_exiting) return;
        if (_vm?.MinimizeToTray == true)
        {
            _window!.Hide();
            _vm.SetWindowVisible(false);
            if (_vm.IsPlaying) _tray?.ShowNotice("AudioFlow is still playing", "Playback continues in the background. Right-click the tray icon to exit.");
        }
        else ExitApp();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try { _vm?.Dispose(); } catch (Exception ex) { Log.Error("Shutdown", ex); }
        _tray?.Dispose();
        _mini?.Close();
        _window?.ForceClose();
        Log.Info("AudioFlow exited");
        Shutdown();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("UI exception", e.Exception);
        e.Handled = true; // keep audio running; the error is logged and visible in diagnostics
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activateEvent?.Dispose();
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
