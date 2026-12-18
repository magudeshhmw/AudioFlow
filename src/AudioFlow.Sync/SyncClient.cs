using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AudioFlow.Protocol;

namespace AudioFlow.Sync;

public sealed record PinnedPc(string NodeId, string Name, byte[] SpkiSha256);

public sealed class PairingFailedException(string reason) : Exception($"Pairing failed: {reason}") { public string Reason { get; } = reason; }

/// <summary>
/// The phone end of protocol/PAIRING.md, in C#. The Android app has the same logic in Kotlin (mobile/sync);
/// this one drives the server in tests and documents the client steps.
/// </summary>
public sealed class SyncClient : IAsyncDisposable
{
    private readonly ECDsa _key;
    private readonly string _nodeId, _name;
    private WsChannel? _ch;
    private TcpClient? _tcp;
    public byte[]? ServerSpki { get; private set; }

    public SyncClient(ECDsa key, string nodeId, string name) { _key = key; _nodeId = nodeId; _name = name; }

    public byte[] Spki => _key.ExportSubjectPublicKeyInfo();

    private async Task ConnectAsync(string host, int port, byte[]? pinnedSpkiHash, CancellationToken ct)
    {
        _tcp = new TcpClient { NoDelay = true };
        await _tcp.ConnectAsync(host, port, ct);
        var ssl = new SslStream(_tcp.GetStream(), false, (_, cert, _, _) =>
        {
            if (cert == null) return false;
            using var c2 = X509CertificateLoader.LoadCertificate(cert.GetRawCertData());
            using var pub = c2.GetECDsaPublicKey();
            if (pub == null) return false;
            ServerSpki = pub.ExportSubjectPublicKeyInfo();
            // Pairing accepts any certificate (the 6-digit code authenticates it); reconnects require the pinned key.
            return pinnedSpkiHash == null || CryptographicOperations.FixedTimeEquals(SHA256.HashData(ServerSpki), pinnedSpkiHash);
        });
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "audioflow-pc",
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        }, ct);
        _ch = await WsChannel.ConnectAsync(ssl, host, ct);
    }

    /// <summary>Pairs. <paramref name="confirm"/> shows the code to the user and returns their answer.</summary>
    public async Task<PinnedPc> PairAsync(string host, int port, Func<string, Task<bool>> confirm, CancellationToken ct = default)
    {
        await ConnectAsync(host, port, null, ct);
        await _ch!.SendAsync(Handshake.Msg("hello", ("mode", "pair"), ("node_id", _nodeId), ("name", _name)), ct);
        var nP = PairingCrypto.NewNonce();
        await _ch.SendAsync(Handshake.Msg("commit", ("commit", PairingCrypto.Hex(PairingCrypto.Commit(Spki, nP)))), ct);
        var pc = await ExpectAsync("pc_nonce", ct);
        var nC = PairingCrypto.FromHex(pc.Str("nonce", 64), 32) ?? throw new PairingFailedException("bad_message");
        string pcNode = pc.Str("node_id", 160) ?? throw new PairingFailedException("bad_message");
        string pcName = pc.Str("name", 128) ?? "PC";
        await _ch.SendAsync(Handshake.Msg("reveal", ("public_key", Convert.ToBase64String(Spki)), ("nonce", PairingCrypto.Hex(nP))), ct);

        string code = PairingCrypto.Sas(ServerSpki!, Spki, nC, nP);
        var pcAnswer = ExpectAsync("pc_confirmed", ct); // the PC user may answer first
        bool yes = await confirm(code);
        await _ch.SendAsync(yes ? Handshake.Msg("phone_confirmed") : Handshake.Msg("rejected", ("reason", "user_rejected")), ct);
        if (!yes) throw new PairingFailedException("user_rejected");
        await pcAnswer;
        await ExpectAsync("paired", ct);
        return new PinnedPc(pcNode, pcName, SHA256.HashData(ServerSpki!));
    }

    /// <summary>Reconnects to a paired PC; the TLS key must match the pin.</summary>
    public async Task AuthenticateAsync(string host, int port, PinnedPc pc, CancellationToken ct = default)
    {
        await ConnectAsync(host, port, pc.SpkiSha256, ct);
        await _ch!.SendAsync(Handshake.Msg("hello", ("mode", "auth"), ("node_id", _nodeId), ("name", _name)), ct);
        var ch = await ExpectAsync("challenge", ct);
        var n = PairingCrypto.FromHex(ch.Str("nonce", 64), 32) ?? throw new PairingFailedException("bad_message");
        var sig = PairingCrypto.Sign(_key, PairingCrypto.AuthMessage(ServerSpki!, n, _nodeId));
        await _ch.SendAsync(Handshake.Msg("auth", ("signature", Convert.ToBase64String(sig))), ct);
        await ExpectAsync("authenticated", ct);
    }

    private async Task<System.Text.Json.Nodes.JsonObject> ExpectAsync(string step, CancellationToken ct)
    {
        var m = Handshake.Read(await _ch!.ReceiveAsync(ct)) ?? throw new PairingFailedException("connection_closed");
        if (m.Step() == "rejected") throw new PairingFailedException(m.Str("reason", 64) ?? "rejected");
        if (m.Step() != step) throw new PairingFailedException($"unexpected_{m.Step()}");
        return m;
    }

    public Task SendAsync(MessageBody body, CancellationToken ct = default) =>
        _ch!.SendAsync(ProtocolCodec.Serialize(new Envelope(1, "m-" + Guid.NewGuid().ToString("N")[..12], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _nodeId, body)), ct);

    public Task SendRawAsync(string text, CancellationToken ct = default) => _ch!.SendAsync(text, ct);
    /// <summary>One binary audio packet (protocol/AUDIO.md); only after <see cref="AuthenticateAsync"/>.</summary>
    public Task SendAudioAsync(byte[] packet, CancellationToken ct = default) => _ch!.SendBinaryAsync(packet, ct);

    /// <summary>Next protocol message (handshake is over), or null when closed.</summary>
    public async Task<Envelope?> ReceiveAsync(CancellationToken ct = default)
    {
        var t = await _ch!.ReceiveAsync(ct);
        if (t == null) return null;
        var r = ProtocolCodec.Parse(t);
        return r.Ok ? r.Message : throw new InvalidDataException($"{r.Error!.Code} {r.Error.Path}");
    }

    public async ValueTask DisposeAsync()
    {
        if (_ch != null) await _ch.DisposeAsync();
        _tcp?.Dispose();
    }
}
