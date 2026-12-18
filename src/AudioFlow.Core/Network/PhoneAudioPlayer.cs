using System.Buffers.Binary;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Engine;

namespace AudioFlow.Core.Network;

/// <summary>
/// Plays audio that a paired phone sends over Wi-Fi on the PC's main (Windows default) output, like any
/// other app. AudioFlow's routing then copies it to every device in the group as usual, so the phone's
/// sound reaches all of them. A jitter buffer (<see cref="BufferMs"/>) absorbs Wi-Fi timing; the drift
/// controller keeps the phone's and the PC's clocks from slowly pulling apart. Lost packets become silence
/// of the same length so timing stays right.
/// </summary>
public sealed class PhoneAudioPlayer : IDisposable
{
    public const int BufferMs = 160;
    private readonly DeviceDiscovery _discovery;
    private readonly object _gate = new();
    private SourceRingBuffer? _ring;
    private OutputStream? _stream;
    private string? _deviceId;
    private int _rate, _channels;
    private uint? _lastSeq;
    private DateTime _lastPacketUtc;
    private readonly Timer _watch;
    private readonly OutputControl _control = new() { DeviceId = "phone", Volume = 1f };
    private readonly EngineParameters _params = new() { BaseLatencyMs = BufferMs, MasterVolume = 1f };
    private bool _starting, _disposed;

    public long PacketsReceived { get; private set; }
    public long PacketsLost { get; private set; }
    public bool IsPlaying => _stream?.Status == StreamStatus.Playing;
    public string? PlayingOn => IsPlaying ? _stream?.DeviceName : null;
    public string Format => _rate > 0 ? $"{_rate} Hz, {_channels} ch" : "";

    public PhoneAudioPlayer(DeviceDiscovery discovery)
    {
        _discovery = discovery;
        _watch = new Timer(_ => Watch(), null, 1000, 1000);
    }

    /// <summary>Feeds one packet (any thread; packets from one phone arrive in order over TCP).</summary>
    public void Push(ReadOnlyMemory<byte> data)
    {
        if (!PhoneAudioPacket.TryParse(data, out var p)) return;
        lock (_gate)
        {
            if (_disposed) return;
            PacketsReceived++;
            _lastPacketUtc = DateTime.UtcNow;
            if (_ring == null || p.SampleRate != _rate || p.Channels != _channels)
            {
                StopLocked();
                _rate = p.SampleRate; _channels = p.Channels;
                _ring = new SourceRingBuffer(_rate, _channels, seconds: 3);
                _lastSeq = null;
            }
            if (_lastSeq is uint last)
            {
                uint gap = p.Sequence - last - 1;
                if (gap > 0 && gap < 50) { PacketsLost += gap; _ring.WriteSilence((int)gap * p.Frames); }
            }
            _lastSeq = p.Sequence;
            var src = p.Pcm.Span;
            var f = new float[src.Length / 2];
            for (int i = 0; i < f.Length; i++) f[i] = BinaryPrimitives.ReadInt16LittleEndian(src[(i * 2)..]) / 32768f;
            _ring.Write(f);
            if (_stream == null && !_starting) { _starting = true; _ = StartAsync(); }
        }
    }

    private async Task StartAsync()
    {
        try
        {
            await _discovery.ComThread.InvokeAsync(() =>
            {
                lock (_gate)
                {
                    _starting = false;
                    if (_disposed || _ring == null || _stream != null) return;
                    var dev = _discovery.GetDefaultDevice();
                    var info = _discovery.DefaultDevice;
                    if (dev == null || info == null) { Log.Warn("Phone audio: no Windows output to play on"); return; }
                    uint mask = _channels == 1 ? 0x4u : 0x3u;
                    var s = new OutputStream(dev, info.Id, info.DisplayName, _ring, mask, _control, _params);
                    s.Start(TimeSpan.FromSeconds(5));
                    _stream = s; _deviceId = info.Id;
                    Log.Info($"Phone audio playing on {info.DisplayName} ({_rate} Hz, {_channels} ch)");
                }
            });
        }
        catch (Exception ex) { lock (_gate) { _starting = false; StopLocked(); } Log.Warn("Phone audio couldn't start: " + ex.Message); }
    }

    private void Watch()
    {
        lock (_gate)
        {
            if (_disposed || _stream == null) return;
            bool idle = DateTime.UtcNow - _lastPacketUtc > TimeSpan.FromSeconds(2);
            bool moved = _discovery.DefaultDevice?.Id != _deviceId;
            bool broken = _stream.Status is not (StreamStatus.Playing or StreamStatus.Starting);
            if (idle) { StopLocked(); Log.Info("Phone audio stopped (the phone stopped sending)"); }
            else if (moved || broken) { StopLocked(); _starting = true; _ = StartAsync(); }
        }
    }

    private void StopLocked()
    {
        try { _stream?.Dispose(); } catch { }
        _stream = null; _deviceId = null;
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; StopLocked(); }
        _watch.Dispose();
    }
}
