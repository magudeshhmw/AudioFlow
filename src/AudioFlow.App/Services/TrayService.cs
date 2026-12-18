using System.Drawing;
using System.Windows.Forms;

namespace AudioFlow.App.Services;

/// <summary>System-tray icon with Open / Start-Stop / Exit.</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _playItem;

    public event Action? OpenRequested;
    public event Action? TogglePlaybackRequested;
    public event Action? ExitRequested;
    public event Action? MiniRequested;

    public TrayService()
    {
        var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/AudioFlow;component/Assets/AudioFlow.ico"))?.Stream;
        _playItem = new ToolStripMenuItem("Start playback", null, (_, _) => TogglePlaybackRequested?.Invoke());
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Open AudioFlow", null, (_, _) => OpenRequested?.Invoke()) { Font = new Font(menu.Font, System.Drawing.FontStyle.Bold) });
        menu.Items.Add(_playItem);
        menu.Items.Add(new ToolStripMenuItem("Mini player", null, (_, _) => MiniRequested?.Invoke()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitRequested?.Invoke()));
        _icon = new NotifyIcon
        {
            Icon = stream != null ? new Icon(stream) : SystemIcons.Application,
            Text = "AudioFlow",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenRequested?.Invoke(); };
    }

    public void SetPlaying(bool playing, string status)
    {
        _playItem.Text = playing ? "Stop playback" : "Start playback";
        string t = "AudioFlow — " + status;
        _icon.Text = t.Length > 63 ? t[..63] : t;
    }

    public void ShowNotice(string title, string text)
    {
        try { _icon.ShowBalloonTip(3000, title, text, ToolTipIcon.Info); } catch { }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
