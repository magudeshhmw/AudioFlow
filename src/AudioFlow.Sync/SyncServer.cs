using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using AudioFlow.Protocol;

namespace AudioFlow.Sync;

/// <summary>A phone asking to pair: the PC shows <see cref="Code"/> and asks the user whether the phone shows the same.</summary>
public sealed record PairingRequest(string NodeId, string Name, string Code);

/// <summary>
/// The PC end: TLS WebSocket server, pairing (only while <see cref="OpenPairing"/> is active), reconnect by signature,
/// then protocol v1. Commands from the phone are passed to <see cref="CommandHandler"/>; its <see cref="Ack"/> is sent
/// back as is, so "completed" is only ever reported if the handler confirmed the change.
/// </summary>
public sealed class SyncServer : IAsyncDisposable
{
    public const int DefaultPort = 47820;
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan UserTimeout = TimeSpan.FromSeconds(120);

    private readonly PcIdentity _id;
    private readonly PairedDevices _paired;
    private readonly string _nodeId;
    private readonly int _requestedPort;
    private readonly IPAddress _bind;
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private readonly object _gate = new();
    private DateTimeOffset _pairingUntil = DateTimeOffset.MinValue;
    private int _pairingFailures;
    private bool _pairingBusy;
    private readonly List<PhoneSession> _sessions = [];

    public SyncServer(PcIdentity id, PairedDevices paired, string nodeId, string name, int port = DefaultPort, IPAddress? bind = null)
    {
        if (!ProtocolCodec.IsValidId(nodeId)) throw new ArgumentException("invalid node id", nameof(nodeId));
        _id = id; _paired = paired; _nodeId = nodeId; Name = name; _requestedPort = port; _bind = bind ?? IPAddress.Any;
    }

    public string Name { get; set; }
    public string AppVersion { get; set; } = "1.0.0";
    public int Port { get; private set; }
    public IReadOnlyList<PhoneSession> Sessions { get { lock (_gate) return _sessions.ToList(); } }

    /// <summary>Shows the code and returns the user's answer. If unset, pairing is always refused.</summary>
    public Func<PairingRequest, CancellationToken, Task<bool>>? ConfirmPairing { get; set; }
    public Func<PhoneSession, Command, Task<Ack>>? CommandHandler { get; set; }
    public Func<Inventory>? InventoryProvider { get; set; }
    public event Action<PhoneSession>? PhoneConnected;
    public event Action<PhoneSession>? PhoneDisconnected;
    public event Action<PhoneSession, Envelope>? MessageReceived;
    /// <summary>A binary audio packet from an authenticated phone (protocol/AUDIO.md). Raised on a network thread.</summary>
    public event Action<PhoneSession, ReadOnlyMemory<byte>>? AudioReceived;
    internal void RaiseAudio(PhoneSession s, ReadOnlyMemory<byte> data) => AudioReceived?.Invoke(s, data);
    public event Action<string>? Log;

    public bool IsPairingOpen { get { lock (_gate) return DateTimeOffset.UtcNow < _pairingUntil; } }

    public void OpenPairing(TimeSpan? window = null)
    {
        lock (_gate) { _pairingUntil = DateTimeOffset.UtcNow + (window ?? TimeSpan.FromMinutes(2)); _pairingFailures = 0; }
    }

    public void ClosePairing() { lock (_gate) _pairingUntil = DateTimeOffset.MinValue; }

    public Task StartAsync()
    {
        _listener = new TcpListener(_bind, _requestedPort);
        _listener.Start(backlog: 8);
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = AcceptLoopAsync();
        Log?.Invoke($"Sync server listening on port {Port}");
        return Task.CompletedTask;
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener!.AcceptTcpClientAsync(_cts.Token); }
            catch (Exception) when (_cts.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => HandleAsync(c));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        var remote = (IPEndPoint)client.Client.RemoteEndPoint!;
        if (!WsChannel.IsLocalNetwork(remote.Address)) { Log?.Invoke($"Refused {remote.Address}: not on the local network"); client.Dispose(); return; }
        client.NoDelay = true;
        WsChannel? ch = null;
        PhoneSession? session = null;
        try
        {
            using var setup = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            setup.CancelAfter(StepTimeout);
            var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _id.Certificate,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
            }, setup.Token);
            ch = await WsChannel.AcceptAsync(ssl, setup.Token);
            var hello = Handshake.Read(await ch.ReceiveAsync(setup.Token));
            string? mode = hello?.Str("mode", 8), node = hello?.Str("node_id", 160), name = hello?.Str("name", 128);
            if (hello?.Step() != "hello" || node == null || !ProtocolCodec.IsValidId(node) || string.IsNullOrWhiteSpace(name))
            { await RejectAsync(ch, "bad_hello"); return; }

            bool ok = mode switch
            {
                "pair" => await PairAsync(ch, node, name!),
                "auth" => await AuthAsync(ch, node),
                _ => false,
            };
            if (!ok) return;

            var phone = _paired.Find(node)!;
            session = new PhoneSession(this, ch, phone.NodeId, phone.Name, remote.Address);
            lock (_gate)
            {
                foreach (var old in _sessions.Where(s => s.NodeId == node).ToList()) old.Abort(); // newest connection wins
                _sessions.Add(session);
            }
            PhoneConnected?.Invoke(session);
            Log?.Invoke($"{phone.Name} connected from {remote.Address}");
            await session.RunAsync(_cts.Token);
        }
        catch (Exception ex) when (ex is IOException or AuthenticationException or OperationCanceledException or System.Net.WebSockets.WebSocketException)
        {
            Log?.Invoke($"Connection from {remote.Address} ended: {ex.Message}");
        }
        finally
        {
            if (session != null)
            {
                lock (_gate) _sessions.Remove(session);
                PhoneDisconnected?.Invoke(session);
            }
            if (ch != null) await ch.DisposeAsync();
            client.Dispose();
        }
    }

    private static Task RejectAsync(WsChannel ch, string reason) => ch.SendAsync(Handshake.Msg("rejected", ("reason", reason)), CancellationToken.None);

    private async Task<bool> PairAsync(WsChannel ch, string node, string name)
    {
        lock (_gate)
        {
            if (DateTimeOffset.UtcNow >= _pairingUntil || ConfirmPairing == null) { _ = RejectAsync(ch, "pairing_closed"); return false; }
            if (_pairingBusy) { _ = RejectAsync(ch, "busy"); return false; }
            _pairingBusy = true;
        }
        bool success = false;
        try
        {
            using var step = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            step.CancelAfter(StepTimeout);
            var commitMsg = Handshake.Read(await ch.ReceiveAsync(step.Token));
            var commit = PairingCrypto.FromHex(commitMsg?.Str("commit", 64), 32);
            if (commitMsg?.Step() != "commit" || commit == null) { await RejectAsync(ch, "bad_message"); return false; }

            var nC = PairingCrypto.NewNonce();
            await ch.SendAsync(Handshake.Msg("pc_nonce", ("node_id", _nodeId), ("name", Name), ("nonce", PairingCrypto.Hex(nC))), step.Token);

            var reveal = Handshake.Read(await ch.ReceiveAsync(step.Token));
            var phoneSpki = PairingCrypto.FromB64(reveal?.Str("public_key", 400), 300);
            var nP = PairingCrypto.FromHex(reveal?.Str("nonce", 64), 32);
            if (reveal?.Step() != "reveal" || phoneSpki == null || nP == null || !PairingCrypto.IsP256Spki(phoneSpki))
            { await RejectAsync(ch, "bad_message"); return false; }
            if (!PairingCrypto.CommitMatches(commit, phoneSpki, nP)) { await RejectAsync(ch, "commit_mismatch"); return false; }

            string code = PairingCrypto.Sas(_id.Spki, phoneSpki, nC, nP);
            using var user = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            user.CancelAfter(UserTimeout);
            // Read the phone's answer concurrently: it may arrive before or after the PC user's.
            var phoneAnswer = ch.ReceiveAsync(user.Token);
            bool pcYes = await ConfirmPairing!(new PairingRequest(node, name, code), user.Token);
            await ch.SendAsync(pcYes ? Handshake.Msg("pc_confirmed") : Handshake.Msg("rejected", ("reason", "user_rejected")), user.Token);
            if (!pcYes) return false;
            var answer = Handshake.Read(await phoneAnswer);
            if (answer?.Step() != "phone_confirmed") return false;

            _paired.AddOrReplace(new PairedPhone(node, name, Convert.ToBase64String(phoneSpki), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            await ch.SendAsync(Handshake.Msg("paired"), user.Token);
            Log?.Invoke($"Paired with {name} ({node})");
            success = true;
            return true;
        }
        finally
        {
            lock (_gate)
            {
                _pairingBusy = false;
                if (success) _pairingUntil = DateTimeOffset.MinValue; // one phone per "Pair a phone" press
                else if (++_pairingFailures >= 3) _pairingUntil = DateTimeOffset.MinValue;
            }
        }
    }

    private async Task<bool> AuthAsync(WsChannel ch, string node)
    {
        var known = _paired.Find(node);
        var n = PairingCrypto.NewNonce();
        await ch.SendAsync(Handshake.Msg("challenge", ("nonce", PairingCrypto.Hex(n))), _cts.Token);
        using var step = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        step.CancelAfter(StepTimeout);
        var auth = Handshake.Read(await ch.ReceiveAsync(step.Token));
        var sig = PairingCrypto.FromB64(auth?.Str("signature", 100), 64);
        if (known == null) { await RejectAsync(ch, "unknown_device"); return false; }
        if (auth?.Step() != "auth" || sig == null || !PairingCrypto.Verify(known.Spki, PairingCrypto.AuthMessage(_id.Spki, n, node), sig))
        { await RejectAsync(ch, "bad_signature"); return false; }
        await ch.SendAsync(Handshake.Msg("authenticated"), step.Token);
        return true;
    }

    /// <summary>Revocation: forget the phone and drop its connection.</summary>
    public bool Unpair(string nodeId)
    {
        bool r = _paired.Remove(nodeId);
        foreach (var s in Sessions.Where(s => s.NodeId == nodeId)) s.Abort();
        return r;
    }

    internal string NodeId => _nodeId;
    internal Envelope NewEnvelope(MessageBody body) => new(ProtocolCodec.CurrentVersion, "m-" + Guid.NewGuid().ToString("N")[..12], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _nodeId, body);
    internal Hello HelloBody() => new(Name, Platform.Windows, AppVersion, ProtocolCodec.SupportedVersions, [Feature.MediaControl, Feature.RemoteVolume]);
    internal async Task OnMessageAsync(PhoneSession s, Envelope e)
    {
        MessageReceived?.Invoke(s, e);
        if (e.Body is Command c)
        {
            Ack ack;
            try { ack = CommandHandler != null ? await CommandHandler(s, c) : new Ack(c.CommandId, AckStatus.Rejected, ReasonCode.UnsupportedAction, "This PC does not accept remote commands."); }
            catch (Exception ex) { ack = new Ack(c.CommandId, AckStatus.Failed, ReasonCode.Internal, ex.Message.Length > 500 ? ex.Message[..500] : ex.Message); }
            await s.SendAsync(ack);
        }
    }
    internal void RaiseLog(string m) => Log?.Invoke(m);

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener?.Stop();
        foreach (var s in Sessions) s.Abort();
        if (_acceptLoop != null) await _acceptLoop;
    }
}

/// <summary>A paired, authenticated phone. Everything it sends has passed the protocol parser.</summary>
public sealed class PhoneSession
{
    private readonly SyncServer _server;
    private readonly WsChannel _ch;
    private readonly CancellationTokenSource _abort = new();
    private long _seq;

    internal PhoneSession(SyncServer server, WsChannel ch, string nodeId, string name, IPAddress address)
    {
        _server = server; _ch = ch; NodeId = nodeId; Name = name; Address = address;
        ch.BinaryHandler = data => { LastSeen = DateTimeOffset.UtcNow; _server.RaiseAudio(this, data); };
    }

    public string NodeId { get; }
    public string Name { get; }
    public IPAddress Address { get; }
    public Hello? PeerHello { get; private set; }
    public int? Version { get; private set; }
    public Inventory? LastInventory { get; private set; }
    public DateTimeOffset LastSeen { get; private set; } = DateTimeOffset.UtcNow;

    public Task SendAsync(MessageBody body) => _ch.SendAsync(ProtocolCodec.Serialize(_server.NewEnvelope(body)), _abort.Token);

    internal static ErrorCode ToWire(ParseErrorCode c) => c switch
    {
        ParseErrorCode.TooLarge => ErrorCode.TooLarge,
        ParseErrorCode.UnsupportedVersion => ErrorCode.UnsupportedVersion,
        ParseErrorCode.UnknownType => ErrorCode.UnknownType,
        ParseErrorCode.UnsupportedAction => ErrorCode.UnsupportedAction,
        _ => ErrorCode.InvalidMessage, // not_json, invalid_envelope, invalid_message
    };

    internal void Abort() { _abort.Cancel(); _ = _ch.CloseAsync(); }

    internal async Task RunAsync(CancellationToken serverCt)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(serverCt, _abort.Token);
        var ct = linked.Token;
        await SendAsync(_server.HelloBody());
        if (_server.InventoryProvider is { } inv) await SendAsync(inv());
        var started = DateTimeOffset.UtcNow;
        var heartbeat = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                if (DateTimeOffset.UtcNow - LastSeen > TimeSpan.FromSeconds(30)) { _server.RaiseLog($"{Name}: no messages for 30 s, closing"); Abort(); return; }
                await SendAsync(new Heartbeat(++_seq, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds));
            }
        }, ct);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var text = await _ch.ReceiveAsync(ct);
                if (text == null) return;
                LastSeen = DateTimeOffset.UtcNow;
                var r = ProtocolCodec.Parse(text);
                if (!r.Ok)
                {
                    var err = r.Error!;
                    if (err.Code == ParseErrorCode.UnsupportedAction && err.CommandId != null)
                        await SendAsync(new Ack(err.CommandId, AckStatus.Rejected, ReasonCode.UnsupportedAction, "This PC doesn't know that action."));
                    else
                        await SendAsync(new ErrorBody(ToWire(err.Code), $"{err.Path}: {err.Detail}", err.MessageId));
                    continue;
                }
                var e = r.Message!;
                if (e.From != NodeId)
                {
                    await SendAsync(new ErrorBody(ErrorCode.Unauthorized, "from does not match the paired device", e.Id));
                    return;
                }
                switch (e.Body)
                {
                    case Hello h:
                        PeerHello = h;
                        Version = ProtocolCodec.Negotiate(h.ProtocolVersions);
                        if (Version == null) { await SendAsync(new ErrorBody(ErrorCode.UnsupportedVersion, "no common protocol version", e.Id)); return; }
                        break;
                    case Inventory i:
                        LastInventory = i;
                        break;
                }
                await _server.OnMessageAsync(this, e);
            }
        }
        catch (OperationCanceledException) { }
    }
}
