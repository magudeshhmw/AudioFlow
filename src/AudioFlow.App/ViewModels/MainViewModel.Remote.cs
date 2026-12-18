using System.Security.Cryptography;
using System.Text;
using AudioFlow.App.Services;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Protocol;
using AudioFlow.Sync;

namespace AudioFlow.App.ViewModels;

/// <summary>
/// Phone remote control: the phone sees and drives the same things as this window: Play/Stop, Master,
/// each device's switch/volume/mute, what's playing on the PC (play/pause/next/previous) and shutdown.
/// Every answer is what the PC actually did (read back after the change), never assumed.
/// </summary>
public sealed partial class MainViewModel
{
    private string _lastAppKey = "";
    private readonly Dictionary<string, string> _lastMediaKeys = new();       // wire session id → what was last sent
    private readonly Dictionary<string, string> _wireToWindowsSession = new(); // wire id → Windows session id

    /// <summary>Windows session ids can hold characters the protocol forbids ("!", spaces); send a stable hash instead.</summary>
    private string WireSessionId(string windowsId)
    {
        string wire = "ms-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(windowsId)))[..16].ToLowerInvariant();
        lock (_wireToWindowsSession) _wireToWindowsSession[wire] = windowsId;
        return wire;
    }

    private string? WindowsSessionId(string? wire)
    {
        if (wire == null) return null;
        lock (_wireToWindowsSession) return _wireToWindowsSession.TryGetValue(wire, out var w) ? w : null;
    }

    private static string Cut(string s, int max, string fallback = "")
    {
        s = string.IsNullOrWhiteSpace(s) ? fallback : s.Trim();
        return s.Length <= max ? s : s[..max];
    }

    /// <summary>UI thread. What the phone's PC tab shows.</summary>
    private AppGroupState BuildAppState()
    {
        int master = (int)Math.Round(MasterVolume);
        var outs = Outputs.Take(64).Select(o => new GroupOutput(
            DeviceRecordFactory.DeviceIdFor(_settings.NodeId, o.Id), Cut(o.Name, 128, "Device"),
            o.Enabled, o.IsPlaying, o.IsSource, o.IsSource ? master : (int)Math.Round(o.Volume), o.Muted)).ToList();
        return new AppGroupState(Engine.IsRunning, master, MasterMuted, outs);
    }

    private static string Key(AppGroupState a) =>
        $"{a.Playing}|{a.MasterVolume}|{a.MasterMuted}|" + string.Join(";", a.Outputs.Select(o => $"{o.DeviceId},{o.Name},{o.Enabled},{o.Playing},{o.IsMain},{o.Volume},{o.Muted}"));

    private MediaSession ToWire(MediaSessionInfo i) => new(
        WireSessionId(i.Id), Cut(i.AppName, 128, "App"), Cut(i.Title, 512), Cut(i.Artist, 512), Cut(i.Album, 512),
        i.State switch
        {
            MediaPlaybackState.Playing => MediaState.Playing,
            MediaPlaybackState.Paused => MediaState.Paused,
            MediaPlaybackState.Stopped or MediaPlaybackState.Closed => MediaState.Stopped,
            MediaPlaybackState.Changing or MediaPlaybackState.Opened => MediaState.Changing,
            _ => MediaState.Unknown,
        },
        i.Duration > TimeSpan.Zero ? (long)i.Position.TotalMilliseconds : null,
        i.Duration > TimeSpan.Zero ? (long)i.Duration.TotalMilliseconds : null,
        i.CanPlay, i.CanPause, i.CanNext, i.CanPrevious, i.CanSeek);

    private static string Key(MediaSession m) =>
        $"{m.AppName}|{m.Title}|{m.Artist}|{m.State}|{m.PositionMs / 1000}|{m.DurationMs}|{m.CanPlay}{m.CanPause}{m.CanNext}{m.CanPrevious}{m.CanSeek}";

    /// <summary>UI thread. Sends what changed since last time to every connected phone (force = everything).</summary>
    private void PushRemoteState(bool force = false)
    {
        if (_phone == null) return;
        var sessions = _phone.Server.Sessions;
        if (sessions.Count == 0) return;
        if (force) { _lastAppKey = ""; _lastMediaKeys.Clear(); }

        var out_ = new List<MessageBody>();
        var app = BuildAppState();
        string k = Key(app);
        if (k != _lastAppKey) { _lastAppKey = k; out_.Add(new Event(EventKind.AppState, App: app)); }

        if (_mediaService?.Available == true)
        {
            var now = _mediaService.Sessions.Select(ToWire).ToList();
            foreach (var m in now)
            {
                string mk = Key(m);
                if (!_lastMediaKeys.TryGetValue(m.SessionId, out var old) || old != mk)
                { _lastMediaKeys[m.SessionId] = mk; out_.Add(new Event(EventKind.MediaSessionChanged, Session: m)); }
            }
            foreach (var gone in _lastMediaKeys.Keys.Except(now.Select(m => m.SessionId)).ToList())
            { _lastMediaKeys.Remove(gone); out_.Add(new Event(EventKind.MediaSessionRemoved, SessionId: gone)); }
        }
        if (out_.Count == 0) return;
        _ = Task.Run(async () =>
        {
            foreach (var s in sessions)
                foreach (var m in out_)
                    try { await s.SendAsync(m); } catch { break; }
        });
    }

    private OutputViewModel? GroupOutputFor(string? wireDeviceId) =>
        wireDeviceId == null ? null : Outputs.FirstOrDefault(o => DeviceRecordFactory.DeviceIdFor(_settings.NodeId, o.Id) == wireDeviceId);

    private static Ack Done(Command c) => new(c.CommandId, AckStatus.Completed, null, null);
    private static Ack No(Command c, ReasonCode r, string msg) => new(c.CommandId, AckStatus.Rejected, r, msg);
    private static Ack Fail(Command c, string msg) => new(c.CommandId, AckStatus.Failed, ReasonCode.Other, msg);

    /// <summary>Network thread. Null = not a remote-control command for the group (the caller handles it).</summary>
    private async Task<Ack?> HandleRemoteAsync(PhoneSession phone, Command c)
    {
        Ack? ack;
        switch (c.Action)
        {
            case CommandAction.MediaPlay or CommandAction.MediaPause or CommandAction.MediaToggle
                or CommandAction.MediaNext or CommandAction.MediaPrevious or CommandAction.MediaSeek:
            {
                var svc = _mediaService;
                if (svc == null || !svc.Available) return No(c, ReasonCode.NotSupportedByDevice, "Media controls aren't available on this PC.");
                var win = WindowsSessionId(c.Target.SessionId);
                if (win == null) return No(c, ReasonCode.UnknownTarget, "That app is no longer playing on the PC.");
                var (ok, msg) = c.Action == CommandAction.MediaSeek
                    ? await _dispatcher.InvokeAsync(() => svc.SeekAsync(win, TimeSpan.FromMilliseconds(c.PositionMs ?? 0))).Task.Unwrap()
                    : await _dispatcher.InvokeAsync(() => svc.SendAsync(win, c.Action switch
                    {
                        CommandAction.MediaPlay => MediaCommand.Play,
                        CommandAction.MediaPause => MediaCommand.Pause,
                        CommandAction.MediaNext => MediaCommand.Next,
                        CommandAction.MediaPrevious => MediaCommand.Previous,
                        _ => MediaCommand.TogglePlayPause,
                    })).Task.Unwrap();
                ack = ok ? Done(c) : Fail(c, msg);
                break;
            }

            case CommandAction.SetEnabled:
                ack = await _dispatcher.InvokeAsync(() =>
                {
                    var o = GroupOutputFor(c.Target.DeviceId);
                    if (o == null) return No(c, ReasonCode.UnknownTarget, "That device isn't in AudioFlow on the PC.");
                    o.Enabled = c.Enabled == true;
                    return o.Enabled == (c.Enabled == true) ? Done(c) : Fail(c, "The PC didn't switch it.");
                });
                break;

            case CommandAction.SetVolume or CommandAction.SetMute:
                // a device in the group: change it the way its card does (same rules, same display)
                ack = await _dispatcher.InvokeAsync(() =>
                {
                    var o = GroupOutputFor(c.Target.DeviceId);
                    if (o == null) return null;
                    if (c.Level is int lvl)
                    {
                        if (o.IsSource) MasterVolume = lvl; else o.Volume = lvl;
                        int back = (int)Math.Round(o.IsSource ? MasterVolume : o.Volume);
                        return back == lvl ? Done(c) : Fail(c, "The PC didn't apply that volume.");
                    }
                    o.Muted = c.Muted == true;
                    return o.Muted == (c.Muted == true) ? Done(c) : Fail(c, "The PC didn't apply mute.");
                });
                if (ack == null) return null; // a PC device that isn't in the group: plain Windows volume
                break;

            case CommandAction.SetMasterVolume:
                ack = await _dispatcher.InvokeAsync(() =>
                {
                    MasterVolume = c.Level ?? 0;
                    return (int)Math.Round(MasterVolume) == c.Level ? Done(c) : Fail(c, "The PC didn't apply that volume.");
                });
                break;

            case CommandAction.SetMasterMute:
                ack = await _dispatcher.InvokeAsync(() => { MasterMuted = c.Muted == true; return MasterMuted == (c.Muted == true) ? Done(c) : Fail(c, "The PC didn't apply mute."); });
                break;

            case CommandAction.PlaybackStart or CommandAction.PlaybackStop:
            {
                bool start = c.Action == CommandAction.PlaybackStart;
                ack = await _dispatcher.InvokeAsync(async () =>
                {
                    if (start && Outputs.Count == 0) return No(c, ReasonCode.InvalidArgs, "Add a device on the PC first.");
                    if (start) await StartPlaybackAsync(); else await StopPlaybackAsync();
                    return Engine.IsRunning == start ? Done(c) : Fail(c, start ? "Playback didn't start. See the PC for details." : "Playback didn't stop.");
                }).Task.Unwrap();
                break;
            }

            case CommandAction.AppShutdown:
            {
                bool disconnect = c.DisconnectBluetooth == true;
                Log.Info($"Shutdown requested from phone {phone.Name} (disconnect Bluetooth: {disconnect})");
                // answer first, then close: the phone hears "accepted" before the link goes away
                _ = Task.Run(async () =>
                {
                    await Task.Delay(400);
                    await _dispatcher.InvokeAsync(() =>
                    {
                        if (disconnect) QuitDisconnectCommand.Execute(null); else QuitRequested?.Invoke();
                    });
                });
                return new Ack(c.CommandId, AckStatus.Accepted, null, disconnect ? "Disconnecting Bluetooth devices, then closing AudioFlow." : "Closing AudioFlow.");
            }

            default:
                return null;
        }
        _ = _dispatcher.BeginInvoke(() => PushRemoteState());
        return ack;
    }
}
