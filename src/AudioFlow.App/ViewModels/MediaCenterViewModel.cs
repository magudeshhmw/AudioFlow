using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using AudioFlow.App.Services;

namespace AudioFlow.App.ViewModels;

/// <summary>
/// Media Center: the apps that publish a Windows media session (Spotify, browsers, Media Player…).
/// Lists every session so the user picks which one to control; commands report what the app actually did.
/// </summary>
public sealed class MediaCenterViewModel : ObservableObject
{
    private readonly MediaSessionService _svc;
    private readonly Action<string, string> _notice;
    private string? _selectedId;
    private MediaSessionInfo? _current;
    private TimeSpan _livePosition;
    private bool _busy;

    public ObservableCollection<MediaSessionInfo> Sessions { get; } = new();

    public MediaCenterViewModel(MediaSessionService svc, Action<string, string> notice)
    {
        _svc = svc;
        _notice = notice;
        _svc.Changed += Reload;
        PlayPauseCommand = new AsyncCommand(() => Send(_current?.State == MediaPlaybackState.Playing ? MediaCommand.Pause : MediaCommand.Play),
            () => _current != null && (_current.CanPlay || _current.CanPause) && !_busy);
        NextCommand = new AsyncCommand(() => Send(MediaCommand.Next), () => _current?.CanNext == true && !_busy);
        PreviousCommand = new AsyncCommand(() => Send(MediaCommand.Previous), () => _current?.CanPrevious == true && !_busy);
        SelectSessionCommand = new RelayCommand(p => { if (p is MediaSessionInfo s) SelectedId = s.Id; });
    }

    public ICommand PlayPauseCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand SelectSessionCommand { get; }

    public bool Available => _svc.Available;
    public string EmptyText => !_svc.Available ? _svc.UnavailableReason ?? "Media controls are unavailable."
        : "Nothing is playing. Start music or a video in any app that shows up in the Windows volume flyout.";

    public string? SelectedId
    {
        get => _selectedId;
        set { if (Set(ref _selectedId, value)) Reload(); }
    }

    public MediaSessionInfo? SelectedSession
    {
        get => _current;
        set { if (value != null) SelectedId = value.Id; }
    }

    public bool HasSession => _current != null;
    public bool HasManySessions => Sessions.Count > 1;
    public string Title => string.IsNullOrWhiteSpace(_current?.Title) ? (_current != null ? "Unknown title" : "Nothing playing") : _current.Title;
    public string Artist => _current?.Artist ?? "";
    public string AppName => _current?.AppName ?? "";
    public BitmapImage? Artwork => _current?.Artwork;
    public bool HasArtwork => _current?.Artwork != null;
    public bool IsMediaPlaying => _current?.State == MediaPlaybackState.Playing;
    public string StateText => _current?.State switch
    {
        MediaPlaybackState.Playing => "Playing",
        MediaPlaybackState.Paused => "Paused",
        MediaPlaybackState.Stopped => "Stopped",
        MediaPlaybackState.Changing => "Loading…",
        null => "",
        _ => "Ready"
    };
    public bool CanSeek => _current?.CanSeek == true;
    public bool HasTimeline => _current != null && _current.Duration > TimeSpan.Zero;
    public double Progress => HasTimeline ? Math.Clamp(_livePosition / _current!.Duration, 0, 1) : 0;
    public string PositionText => HasTimeline ? Fmt(_livePosition) : "";
    public string DurationText => HasTimeline ? Fmt(_current!.Duration) : "";
    public int SessionCount => Sessions.Count;

    private static string Fmt(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"mm\:ss");

    private void Reload()
    {
        var list = _svc.Sessions;
        Sessions.Clear();
        foreach (var s in list) Sessions.Add(s);
        _current = list.FirstOrDefault(s => s.Id == _selectedId)
                   ?? list.FirstOrDefault(s => s.Id == _svc.SystemCurrentId)
                   ?? list.FirstOrDefault(s => s.State == MediaPlaybackState.Playing)
                   ?? list.FirstOrDefault();
        UpdateLivePosition();
        OnPropertyChanged(string.Empty);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Called by the UI timer: apps update the timeline only every few seconds, so extrapolate while playing.</summary>
    public void Tick()
    {
        if (_current == null || !HasTimeline) return;
        UpdateLivePosition();
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(PositionText));
    }

    private void UpdateLivePosition()
    {
        if (_current == null) { _livePosition = TimeSpan.Zero; return; }
        _livePosition = _current.Position;
        if (_current.State == MediaPlaybackState.Playing)
        {
            var elapsed = DateTimeOffset.Now - _current.PositionUpdated;
            if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(6)) _livePosition += elapsed;
        }
        if (_current.Duration > TimeSpan.Zero && _livePosition > _current.Duration) _livePosition = _current.Duration;
    }

    private async Task Send(MediaCommand cmd)
    {
        if (_current == null) return;
        _busy = true;
        try
        {
            var (ok, msg) = await _svc.SendAsync(_current.Id, cmd);
            if (!ok) _notice("Couldn't control the player", msg);
        }
        finally { _busy = false; CommandManager.InvalidateRequerySuggested(); }
    }

    public async Task SeekToAsync(double fraction)
    {
        if (_current == null || !CanSeek) return;
        var (ok, msg) = await _svc.SeekAsync(_current.Id, TimeSpan.FromTicks((long)(_current.Duration.Ticks * Math.Clamp(fraction, 0, 1))));
        if (!ok) _notice("Couldn't seek", msg);
    }
}
