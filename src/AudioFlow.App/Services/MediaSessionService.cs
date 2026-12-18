using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AudioFlow.Core.Diagnostics;
using Windows.Media.Control;

namespace AudioFlow.App.Services;

/// <summary>One media session as Windows reports it (an app that registered with the system media controls).</summary>
public sealed record MediaSessionInfo(
    string Id, string AppName, string Title, string Artist, string Album,
    MediaPlaybackState State, TimeSpan Position, TimeSpan Duration, DateTimeOffset PositionUpdated,
    bool CanPlay, bool CanPause, bool CanNext, bool CanPrevious, bool CanSeek, BitmapImage? Artwork);

public enum MediaPlaybackState { Unknown, Closed, Opened, Changing, Stopped, Playing, Paused }

public enum MediaCommand { Play, Pause, TogglePlayPause, Next, Previous }

/// <summary>
/// Windows media sessions via GlobalSystemMediaTransportControlsSessionManager (the same source as the
/// Windows volume flyout). Every command returns what the app actually did: the "Tryâ€¦" result from Windows,
/// then the state the session reports afterwards. Apps choose which commands they support; unsupported
/// commands are reported as such rather than pretended.
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private readonly Dispatcher _ui;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly Dictionary<string, GlobalSystemMediaTransportControlsSession> _sessions = new();
    private readonly Dictionary<string, MediaSessionInfo> _info = new();
    private readonly DispatcherTimer _debounce;

    public event Action? Changed;
    public bool Available { get; private set; }
    public string? UnavailableReason { get; private set; }
    /// <summary>The session Windows currently considers active (what media keys control).</summary>
    public string? SystemCurrentId { get; private set; }
    public IReadOnlyList<MediaSessionInfo> Sessions => _info.Values.OrderByDescending(s => s.Id == SystemCurrentId).ThenBy(s => s.AppName).ToList();

    public MediaSessionService(Dispatcher ui)
    {
        _ui = ui;
        _debounce = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, async (_, _) => { _debounce!.Stop(); await RefreshAllAsync(); }, ui);
        _debounce.Stop();
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => Schedule();
            _manager.CurrentSessionChanged += (_, _) => Schedule();
            Available = true;
            await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            Available = false;
            UnavailableReason = "Windows media controls aren't available on this PC.";
            Log.Warn($"Media sessions unavailable: {ex.Message}");
            Changed?.Invoke();
        }
    }

    private void Schedule() => _ui.BeginInvoke(() => { _debounce.Stop(); _debounce.Start(); });

    private async Task RefreshAllAsync()
    {
        if (_manager == null) return;
        var current = _manager.GetCurrentSession();
        SystemCurrentId = current?.SourceAppUserModelId;
        var live = _manager.GetSessions().ToList();
        var ids = live.Select(s => s.SourceAppUserModelId).ToHashSet();
        foreach (var gone in _sessions.Keys.Where(k => !ids.Contains(k)).ToList()) { _sessions.Remove(gone); _info.Remove(gone); }
        foreach (var s in live)
        {
            if (!_sessions.ContainsKey(s.SourceAppUserModelId))
            {
                _sessions[s.SourceAppUserModelId] = s;
                s.MediaPropertiesChanged += (_, _) => Schedule();
                s.PlaybackInfoChanged += (_, _) => Schedule();
                s.TimelinePropertiesChanged += (_, _) => Schedule();
            }
            try { _info[s.SourceAppUserModelId] = await ReadAsync(s); }
            catch (Exception ex) { Log.Warn($"Media session read failed ({s.SourceAppUserModelId}): {ex.Message}"); }
        }
        Changed?.Invoke();
    }

    private async Task<MediaSessionInfo> ReadAsync(GlobalSystemMediaTransportControlsSession s)
    {
        string id = s.SourceAppUserModelId;
        GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
        try { props = await s.TryGetMediaPropertiesAsync(); } catch { }
        var pb = s.GetPlaybackInfo();
        var tl = s.GetTimelineProperties();
        var c = pb?.Controls;
        BitmapImage? art = null;
        if (props?.Thumbnail != null)
        {
            // Keep the previous artwork if the track didn't change (avoids flicker and re-decoding).
            if (_info.TryGetValue(id, out var prev) && prev.Title == props.Title && prev.Artist == props.Artist) art = prev.Artwork;
            else art = await LoadArtworkAsync(props.Thumbnail);
        }
        var state = pb?.PlaybackStatus switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => MediaPlaybackState.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => MediaPlaybackState.Paused,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => MediaPlaybackState.Stopped,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => MediaPlaybackState.Changing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => MediaPlaybackState.Opened,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed => MediaPlaybackState.Closed,
            _ => MediaPlaybackState.Unknown
        };
        var duration = tl != null ? tl.EndTime - tl.StartTime : TimeSpan.Zero;
        return new MediaSessionInfo(id, AppNameFor(id), props?.Title ?? "", props?.Artist ?? "", props?.AlbumTitle ?? "",
            state, tl?.Position ?? TimeSpan.Zero, duration < TimeSpan.Zero ? TimeSpan.Zero : duration, tl?.LastUpdatedTime ?? DateTimeOffset.Now,
            c?.IsPlayEnabled == true, c?.IsPauseEnabled == true, c?.IsNextEnabled == true, c?.IsPreviousEnabled == true,
            c?.IsPlaybackPositionEnabled == true && duration > TimeSpan.Zero, art);
    }

    private static async Task<BitmapImage?> LoadArtworkAsync(Windows.Storage.Streams.IRandomAccessStreamReference reference)
    {
        try
        {
            using var stream = await reference.OpenReadAsync();
            using var net = stream.AsStreamForRead();
            var ms = new MemoryStream();
            await net.CopyToAsync(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 256;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// <summary>Readable app name: the Store app's display name when Windows knows it, else the exe name without ".exe".</summary>
    public static string AppNameFor(string aumid)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) // Windows 10 2004+; older: name from the app id below
        try
        {
            var info = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(aumid);
            if (!string.IsNullOrWhiteSpace(info?.DisplayInfo?.DisplayName)) return info.DisplayInfo.DisplayName;
        }
        catch { }
        string n = aumid;
        int bang = n.LastIndexOf('!'); if (bang >= 0) n = n[(bang + 1)..];
        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        int dot = n.LastIndexOf('.'); if (dot >= 0 && dot < n.Length - 1 && !n.Contains(' ')) n = n[(dot + 1)..];
        return n.Length > 0 ? char.ToUpperInvariant(n[0]) + n[1..] : aumid;
    }

    /// <summary>Sends a command and reports the real outcome.</summary>
    public async Task<(bool ok, string message)> SendAsync(string sessionId, MediaCommand cmd)
    {
        if (!_sessions.TryGetValue(sessionId, out var s)) return (false, "That app is no longer playing.");
        try
        {
            bool accepted = cmd switch
            {
                MediaCommand.Play => await s.TryPlayAsync(),
                MediaCommand.Pause => await s.TryPauseAsync(),
                MediaCommand.TogglePlayPause => await s.TryTogglePlayPauseAsync(),
                MediaCommand.Next => await s.TrySkipNextAsync(),
                MediaCommand.Previous => await s.TrySkipPreviousAsync(),
                _ => false
            };
            Log.Info($"Media {cmd} â†’ {AppNameFor(sessionId)}: {(accepted ? "accepted" : "refused")}");
            return accepted ? (true, "") : (false, $"{AppNameFor(sessionId)} didn't accept {Describe(cmd)}.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public async Task<(bool ok, string message)> SeekAsync(string sessionId, TimeSpan position)
    {
        if (!_sessions.TryGetValue(sessionId, out var s)) return (false, "That app is no longer playing.");
        try
        {
            var tl = s.GetTimelineProperties();
            long ticks = (tl.StartTime + position).Ticks;
            bool ok = await s.TryChangePlaybackPositionAsync(ticks);
            return ok ? (true, "") : (false, $"{AppNameFor(sessionId)} doesn't allow seeking.");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    private static string Describe(MediaCommand c) => c switch
    {
        MediaCommand.Next => "Next",
        MediaCommand.Previous => "Previous",
        MediaCommand.Play => "Play",
        MediaCommand.Pause => "Pause",
        _ => "Play/Pause"
    };

    public void Dispose() => _debounce.Stop();
}
