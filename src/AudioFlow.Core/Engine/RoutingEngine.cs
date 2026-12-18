using AudioFlow.Core.Dsp;
using System.Collections.Concurrent;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Engine;

/// <summary>
/// The routing supervisor: one loopback source → N output streams.
/// All structural changes (start/stop/open/close/recover) are serialised on the shared COM thread.
/// Volume/mute/delay changes are lock-free writes into <see cref="OutputControl"/> and apply immediately.
/// Policy:
///  * The source endpoint is never opened as an output (feedback prevention).
///  * Windows default device is never changed; in FollowDefault mode the source follows it.
///  * Lost outputs are retried with back-off (1, 2, 5, 10 s) once Windows reports the endpoint active again.
/// </summary>
public sealed class RoutingEngine : IDisposable
{
    private readonly DeviceDiscovery _discovery;
    private readonly ComThread _com;
    private readonly ConcurrentDictionary<string, OutputControl> _controls = new();
    private readonly List<string> _order = new();
    private readonly Dictionary<string, OutputStream> _streams = new();
    private readonly ConcurrentDictionary<string, RetryState> _retry = new();
    private volatile IReadOnlyDictionary<string, OutputStream> _published = new Dictionary<string, OutputStream>();
    private LoopbackSource? _source;
    private volatile LoopbackSource? _publishedSource;
    private RetryState _sourceRetry = new();
    private volatile bool _running;
    private volatile EngineState _state = EngineState.Stopped;
    private volatile string _message = "";
    private Timer? _timer;
    private bool _disposed;

    private static readonly TimeSpan[] Backoff = { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10) };

    private sealed class RetryState
    {
        public int Failures;
        public DateTime NextAttemptUtc;
        public string LastError = "";
        public void Fail(string error)
        {
            LastError = error;
            NextAttemptUtc = DateTime.UtcNow + Backoff[Math.Min(Failures, Backoff.Length - 1)];
            Failures++;
        }
        public void Clear() { Failures = 0; NextAttemptUtc = DateTime.MinValue; LastError = ""; }
    }

    public EngineParameters Parameters { get; } = new();
    public SourceMode SourceMode { get; private set; } = SourceMode.FollowDefault;
    public string? SourceDeviceId { get; private set; }
    /// <summary>Reopen outputs automatically when their endpoint becomes active again.</summary>
    public bool AutoReconnect { get; set; } = true;
    public bool IsRunning => _running;

    /// <summary>Raised on the COM thread whenever the structure changes (stream opened/closed, state change).</summary>
    public event Action? Changed;

    public RoutingEngine(DeviceDiscovery discovery)
    {
        _discovery = discovery;
        _com = discovery.ComThread;
        _discovery.DevicesChanged += _ => _com.TryPost(Supervise);
        _timer = new Timer(_ => _com.TryPost(Supervise), null, 500, 500);
    }

    // ───────────── configuration ─────────────

    public IReadOnlyList<OutputControl> Outputs
    {
        get { lock (_order) return _order.Select(id => _controls[id]).ToList(); }
    }

    public OutputControl? GetOutput(string id) => _controls.TryGetValue(id, out var c) ? c : null;

    /// <summary>The shared source stream while playing (null when stopped). Used to schedule probes.</summary>
    public SourceRingBuffer? SourceRing => _publishedSource?.Ring;

    /// <summary>Gives one playing output a probe plan (or clears it with null). False if that output isn't running.</summary>
    public bool SetProbe(string deviceId, ProbePlan? plan)
    {
        if (!_published.TryGetValue(deviceId, out var s) || s.Reader is not { } r) return false;
        r.Probe = plan;
        return true;
    }

    /// <summary>Removes every probe (always call after a measurement, also on failure).</summary>
    public void ClearProbes()
    {
        foreach (var s in _published.Values) if (s.Reader is { } r) r.Probe = null;
    }

    public OutputControl AddOutput(string deviceId, string name, float volume = 0.8f, bool muted = false, bool enabled = true, int delayMs = 0)
    {
        var c = _controls.GetOrAdd(deviceId, id => new OutputControl { DeviceId = id });
        c.Name = name; c.Volume = volume; c.Muted = muted; c.Enabled = enabled; c.DelayMs = delayMs;
        lock (_order) if (!_order.Contains(deviceId)) _order.Add(deviceId);
        _com.TryPost(Supervise);
        return c;
    }

    public Task RemoveOutputAsync(string deviceId) => _com.InvokeAsync(() =>
    {
        lock (_order) _order.Remove(deviceId);
        _controls.TryRemove(deviceId, out _);
        _retry.TryRemove(deviceId, out _);
        CloseStream(deviceId, "removed");
        Publish();
    });

    public void SetVolume(string id, float v) { if (GetOutput(id) is { } c) c.Volume = v; }
    public void SetMuted(string id, bool m) { if (GetOutput(id) is { } c) c.Muted = m; }
    public void SetDelay(string id, int ms) { if (GetOutput(id) is { } c) c.DelayMs = ms; }
    public void SetRole(string id, ChannelRole role) { if (GetOutput(id) is { } c) c.Role = role; }
    public void SetEnabled(string id, bool e)
    {
        if (GetOutput(id) is { } c) { c.Enabled = e; _com.TryPost(Supervise); }
    }

    public Task SetSourceAsync(SourceMode mode, string? deviceId) => _com.InvokeAsync(() =>
    {
        SourceMode = mode;
        SourceDeviceId = mode == SourceMode.SpecificDevice ? deviceId : null;
        _sourceRetry.Clear();
        if (_source != null && _source.DeviceId != ResolveSourceId()) StopPipeline("source changed");
        Supervise();
    });

    /// <summary>Closes and reopens one output immediately, clearing its back-off.</summary>
    public Task RestartOutputAsync(string id) => _com.InvokeAsync(() =>
    {
        if (_retry.TryGetValue(id, out var r)) r.Clear();
        CloseStream(id, "manual restart");
        Supervise();
    });

    // ───────────── lifecycle ─────────────

    public Task StartAsync() => _com.InvokeAsync(() =>
    {
        if (_running) return;
        Log.Info($"Engine start requested ({_controls.Count} output(s), base latency {Parameters.BaseLatencyMs} ms)");
        _running = true;
        _sourceRetry.Clear();
        foreach (var r in _retry.Values) r.Clear();
        _state = EngineState.Starting;
        Supervise();
    });

    public Task StopAsync() => _com.InvokeAsync(() =>
    {
        if (!_running && _source == null) return;
        _running = false;
        StopPipeline("stopped by user");
        _state = EngineState.Stopped;
        _message = "";
        Log.Info("Engine stopped");
        Publish();
    });

    private string? ResolveSourceId() => SourceMode == SourceMode.FollowDefault
        ? _discovery.Devices.FirstOrDefault(d => d.IsDefault)?.Id
        : SourceDeviceId;

    private void StopPipeline(string reason)
    {
        foreach (var id in _streams.Keys.ToList()) CloseStream(id, reason);
        if (_source != null)
        {
            Log.Info($"Stopping source {_source.DeviceName}: {reason}");
            _source.Dispose();
            _source = null;
        }
        Publish();
    }

    private void CloseStream(string id, string reason)
    {
        if (_streams.Remove(id, out var s))
        {
            Log.Info($"Closing output {s.DeviceName}: {reason}");
            s.Dispose();
        }
    }

    /// <summary>The reconcile loop. Runs on the COM thread (timer, device changes, commands).</summary>
    private void Supervise()
    {
        if (_disposed || !_running) return;
        try
        {
            var devices = _discovery.Devices;
            string? wantedSource = ResolveSourceId();

            // ── source ──
            if (_source != null && (_source.Status is SourceStatus.DeviceLost or SourceStatus.Faulted or SourceStatus.Stopped || _source.DeviceId != wantedSource))
            {
                string why = _source.DeviceId != wantedSource ? "default output changed" : _source.Message;
                if (_source.Status != SourceStatus.Running) _sourceRetry.Fail(_source.Message);
                StopPipeline(why);
            }
            if (_source == null)
            {
                var info = wantedSource == null ? null : devices.FirstOrDefault(d => d.Id == wantedSource);
                if (info == null || info.State != EndpointState.Active)
                {
                    SetState(EngineState.WaitingForSource, info == null ? "No audio source device is available" : $"Waiting for {info.DisplayName}");
                    return;
                }
                if (DateTime.UtcNow < _sourceRetry.NextAttemptUtc) return;
                var dev = _discovery.GetDevice(info.Id);
                if (dev == null) { _sourceRetry.Fail("not found"); return; }
                var src = new LoopbackSource(dev, info.Id, info.DisplayName);
                try
                {
                    src.Start(TimeSpan.FromSeconds(5));
                    _source = src;
                    _publishedSource = src;
                    _sourceRetry.Clear();
                }
                catch (Exception ex)
                {
                    src.Dispose();
                    _sourceRetry.Fail(ex.Message);
                    SetState(EngineState.Faulted, $"Can't capture from {info.DisplayName}: {ex.Message}");
                    return;
                }
            }

            // ── outputs ──
            List<string> order; lock (_order) order = _order.ToList();
            bool changed = false;
            foreach (var id in order)
            {
                if (!_controls.TryGetValue(id, out var control)) continue;
                _streams.TryGetValue(id, out var stream);
                bool desired = control.Enabled && id != _source.DeviceId;
                if (!desired)
                {
                    if (stream != null) { CloseStream(id, control.Enabled ? "is the audio source" : "disabled"); changed = true; }
                    continue;
                }
                var retry = _retry.TryGetValue(id, out var r) ? r : _retry[id] = new RetryState();
                if (stream != null)
                {
                    if (stream.Status is StreamStatus.DeviceLost or StreamStatus.Stalled or StreamStatus.Faulted or StreamStatus.Stopped)
                    {
                        retry.Fail(stream.Message);
                        CloseStream(id, stream.Status.ToString());
                        changed = true;
                    }
                    else
                    {
                        if (retry.Failures > 0 && DateTime.UtcNow - stream.StartedUtc > TimeSpan.FromSeconds(30)) retry.Clear();
                        continue;
                    }
                }
                var info = devices.FirstOrDefault(d => d.Id == id);
                if (info == null || info.State != EndpointState.Active) continue;
                if (retry.Failures > 0 && !AutoReconnect) continue;
                if (DateTime.UtcNow < retry.NextAttemptUtc) continue;
                if (info.Kind == DeviceKind.BluetoothHandsFree)
                    Log.Warn($"{info.DisplayName} is a hands-free endpoint: opening it switches the headset to call quality");

                var dev = _discovery.GetDevice(id);
                if (dev == null) { retry.Fail("not found"); continue; }
                var os = new OutputStream(dev, id, info.DisplayName, _source.Ring, _source.Format.ChannelMask, control, Parameters);
                try
                {
                    os.Start(TimeSpan.FromSeconds(5));
                    _streams[id] = os;
                    changed = true;
                }
                catch (Exception ex)
                {
                    retry.Fail(os.Message.Length > 0 ? os.Message : ex.Message);
                    os.Dispose();
                    changed = true;
                }
            }
            // Streams for outputs no longer in the group.
            foreach (var id in _streams.Keys.Where(k => !_controls.ContainsKey(k)).ToList()) { CloseStream(id, "removed"); changed = true; }

            SetState(EngineState.Running, $"Playing from {_source.DeviceName}");
            if (changed) Publish();
        }
        catch (Exception ex)
        {
            Log.Error("Supervisor error", ex);
            SetState(EngineState.Faulted, ex.Message);
        }
    }

    private void SetState(EngineState s, string msg)
    {
        if (_state == s && _message == msg) return;
        _state = s;
        _message = msg;
        if (s is EngineState.Faulted or EngineState.WaitingForSource) Log.Warn($"Engine {s}: {msg}"); else Log.Info($"Engine {s}: {msg}");
        Publish();
    }

    private void Publish()
    {
        _published = new Dictionary<string, OutputStream>(_streams);
        _publishedSource = _source;
        try { Changed?.Invoke(); } catch (Exception ex) { Log.Error("Changed handler failed", ex); }
    }

    // ───────────── snapshots (any thread) ─────────────

    public EngineSnapshot GetSnapshot()
    {
        var src = _publishedSource;
        var streams = _published;
        var devices = _discovery.Devices;
        SourceSnapshot? ss = src == null || src.Status != SourceStatus.Running ? null
            : new SourceSnapshot(src.DeviceId, src.DeviceName, src.Format, src.Peak, src.FramesCaptured, src.Discontinuities, src.EventDriven);

        var outs = new List<OutputSnapshot>();
        foreach (var c in Outputs)
        {
            var info = devices.FirstOrDefault(d => d.Id == c.DeviceId);
            string name = info?.DisplayName ?? c.Name;
            if (streams.TryGetValue(c.DeviceId, out var s) && s.Status == StreamStatus.Playing && s.Reader is { } rd)
            {
                outs.Add(new OutputSnapshot(c.DeviceId, name, OutputStatus.Playing, "", rd.LastPeak,
                    rd.LastQueueSeconds * 1000, rd.LastDelaySeconds * 1000 + s.StreamLatencyMs, s.StreamLatencyMs,
                    rd.Controller.DriftPpm, rd.Underruns, rd.Resyncs, s.FramesWritten, s.Format, DateTime.UtcNow - s.StartedUtc));
                continue;
            }
            OutputStatus st; string msg = "";
            if (!_running) st = OutputStatus.Stopped;
            else if (!c.Enabled) st = OutputStatus.Disabled;
            else if (src != null && c.DeviceId == src.DeviceId) { st = OutputStatus.Excluded; msg = "This is the audio source — it already plays the sound"; }
            else if (info == null || info.State != EndpointState.Active) { st = OutputStatus.WaitingForDevice; msg = info?.StateLabel ?? "Not found"; }
            else if (_retry.TryGetValue(c.DeviceId, out var r) && r.Failures > 0)
            {
                st = AutoReconnect ? OutputStatus.Reconnecting : OutputStatus.Faulted;
                msg = r.LastError;
            }
            else st = OutputStatus.Starting;
            outs.Add(new OutputSnapshot(c.DeviceId, name, st, msg, 0, 0, 0, 0, 0, 0, 0, 0, null, TimeSpan.Zero));
        }
        return new EngineSnapshot(_running ? _state : EngineState.Stopped, _message, ss, outs);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _timer?.Dispose();
        _timer = null;
        try { _com.Invoke(() => { _running = false; StopPipeline("shutdown"); _disposed = true; }); } catch { }
    }
}
