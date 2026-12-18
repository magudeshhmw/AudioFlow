using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using AudioFlow.Protocol;

namespace AudioFlow.Sync;

/// <summary>One WebSocket over an already-authenticated TLS stream, carrying UTF-8 text frames.</summary>
public sealed class WsChannel : IAsyncDisposable
{
    public const string PathName = "/audioflow";
    private const string Guid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private readonly WebSocket _ws;
    private readonly Stream _stream;
    private readonly SemaphoreSlim _send = new(1, 1);

    private WsChannel(WebSocket ws, Stream stream) { _ws = ws; _stream = stream; }

    public bool IsOpen => _ws.State == WebSocketState.Open;

    /// <summary>Server side: read the HTTP upgrade request and answer 101, or 400 and throw.</summary>
    public static async Task<WsChannel> AcceptAsync(Stream s, CancellationToken ct)
    {
        var head = await ReadHeadAsync(s, ct);
        var lines = head.Split("\r\n");
        var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0].Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First()[1].Trim());
        bool ok = lines[0] == $"GET {PathName} HTTP/1.1"
            && headers.TryGetValue("upgrade", out var up) && up.Equals("websocket", StringComparison.OrdinalIgnoreCase)
            && headers.TryGetValue("sec-websocket-version", out var v) && v == "13"
            && headers.TryGetValue("sec-websocket-key", out var key) && key.Length is > 0 and < 64;
        if (!ok)
        {
            await s.WriteAsync("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
            throw new IOException("not an AudioFlow WebSocket request");
        }
        string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(headers["sec-websocket-key"] + Guid)));
        await s.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), ct);
        return new WsChannel(WebSocket.CreateFromStream(s, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(15) }), s);
    }

    /// <summary>Client side: send the upgrade request and check the 101 answer.</summary>
    public static async Task<WsChannel> ConnectAsync(Stream s, string host, CancellationToken ct)
    {
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        await s.WriteAsync(Encoding.ASCII.GetBytes(
            $"GET {PathName} HTTP/1.1\r\nHost: {host}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n"), ct);
        var head = await ReadHeadAsync(s, ct);
        string expect = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + Guid)));
        if (!head.StartsWith("HTTP/1.1 101", StringComparison.Ordinal) || !head.Contains($"Sec-WebSocket-Accept: {expect}", StringComparison.OrdinalIgnoreCase))
            throw new IOException("server refused the WebSocket upgrade");
        return new WsChannel(WebSocket.CreateFromStream(s, new WebSocketCreationOptions { IsServer = false, KeepAliveInterval = TimeSpan.FromSeconds(15) }), s);
    }

    private static async Task<string> ReadHeadAsync(Stream s, CancellationToken ct)
    {
        var buf = new List<byte>(512);
        var one = new byte[1];
        while (buf.Count < 8192)
        {
            if (await s.ReadAsync(one, ct) == 0) throw new IOException("connection closed during upgrade");
            buf.Add(one[0]);
            int n = buf.Count;
            if (n >= 4 && buf[n - 4] == '\r' && buf[n - 3] == '\n' && buf[n - 2] == '\r' && buf[n - 1] == '\n')
                return Encoding.ASCII.GetString(buf.ToArray(), 0, n - 4);
        }
        throw new IOException("upgrade request too large");
    }

    public async Task SendAsync(string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > ProtocolCodec.MaxMessageBytes) throw new InvalidOperationException("message too large");
        await _send.WaitAsync(ct);
        try { await _ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct); }
        finally { _send.Release(); }
    }

    public async Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        if (data.Length > MaxBinaryBytes) throw new InvalidOperationException("message too large");
        await _send.WaitAsync(ct);
        try { await _ws.SendAsync(data, WebSocketMessageType.Binary, endOfMessage: true, ct); }
        finally { _send.Release(); }
    }

    /// <summary>Largest binary (audio) message accepted.</summary>
    public const int MaxBinaryBytes = 64 * 1024;
    /// <summary>
    /// Receives binary messages (phone audio, protocol/AUDIO.md) once the session is authenticated. While
    /// null, a binary message closes the channel (pairing and authentication are text only).
    /// </summary>
    public Action<ReadOnlyMemory<byte>>? BinaryHandler { get; set; }

    /// <summary>Next text message, or null when the peer closed. Oversized messages close the channel.</summary>
    public async Task<string?> ReceiveAsync(CancellationToken ct)
    {
        var buf = new byte[16 * 1024];
        using var ms = new MemoryStream();
        bool binary = false;
        while (true)
        {
            var r = await _ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            if (r.MessageType == WebSocketMessageType.Binary || binary)
            {
                if (BinaryHandler is not { } bh) { await CloseAsync(WebSocketCloseStatus.InvalidMessageType, "text only"); return null; }
                binary = true;
                ms.Write(buf, 0, r.Count);
                if (ms.Length > MaxBinaryBytes) { await CloseAsync(WebSocketCloseStatus.MessageTooBig, "too large"); return null; }
                if (r.EndOfMessage)
                {
                    bh(ms.ToArray());
                    ms.SetLength(0); binary = false;
                }
                continue;
            }
            ms.Write(buf, 0, r.Count);
            if (ms.Length > ProtocolCodec.MaxMessageBytes) { await CloseAsync(WebSocketCloseStatus.MessageTooBig, "too large"); return null; }
            if (r.EndOfMessage) break;
        }
        try { return new UTF8Encoding(false, true).GetString(ms.GetBuffer(), 0, (int)ms.Length); }
        catch (DecoderFallbackException) { await CloseAsync(WebSocketCloseStatus.InvalidPayloadData, "bad utf-8"); return null; }
    }

    public async Task CloseAsync(WebSocketCloseStatus status = WebSocketCloseStatus.NormalClosure, string reason = "bye")
    {
        try
        {
            if (_ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await _ws.CloseOutputAsync(status, reason, new CancellationTokenSource(TimeSpan.FromSeconds(2)).Token);
        }
        catch (Exception) { /* already gone */ }
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        _ws.Dispose();
        await _stream.DisposeAsync();
    }

    /// <summary>Private (local-network) addresses only: loopback, RFC 1918, link-local, ULA.</summary>
    public static bool IsLocalNetwork(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return true;
        var b = a.GetAddressBytes();
        if (b.Length == 4)
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        return (b[0] & 0xFE) == 0xFC || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80);
    }
}
