using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace AudioFlow.Sync;

/// <summary>The byte-exact computations of protocol/PAIRING.md. Pure functions; checked against shared test vectors.</summary>
public static class PairingCrypto
{
    public const int NonceBytes = 32;
    private static readonly byte[] SasLabel = Encoding.UTF8.GetBytes("audioflow-sas-v1");
    private static readonly byte[] AuthLabel = Encoding.UTF8.GetBytes("audioflow-auth-v1");

    /// <summary>LP(x): 2-byte big-endian length, then x.</summary>
    public static byte[] Lp(ReadOnlySpan<byte> x)
    {
        if (x.Length > ushort.MaxValue) throw new ArgumentException("field too long", nameof(x));
        var r = new byte[2 + x.Length];
        BinaryPrimitives.WriteUInt16BigEndian(r, (ushort)x.Length);
        x.CopyTo(r.AsSpan(2));
        return r;
    }

    private static byte[] Concat(params byte[][] parts)
    {
        var r = new byte[parts.Sum(p => p.Length)];
        int o = 0;
        foreach (var p in parts) { p.CopyTo(r, o); o += p.Length; }
        return r;
    }

    public static byte[] NewNonce() => RandomNumberGenerator.GetBytes(NonceBytes);

    public static byte[] Commit(byte[] phoneSpki, byte[] phoneNonce) => SHA256.HashData(Concat(Lp(phoneSpki), Lp(phoneNonce)));

    public static bool CommitMatches(byte[] commit, byte[] phoneSpki, byte[] phoneNonce) =>
        commit.Length == 32 && CryptographicOperations.FixedTimeEquals(commit, Commit(phoneSpki, phoneNonce));

    /// <summary>The 6-digit code both screens show.</summary>
    public static string Sas(byte[] pcSpki, byte[] phoneSpki, byte[] pcNonce, byte[] phoneNonce)
    {
        var h = SHA256.HashData(Concat(SasLabel, Lp(pcSpki), Lp(phoneSpki), Lp(pcNonce), Lp(phoneNonce)));
        uint v = BinaryPrimitives.ReadUInt32BigEndian(h) % 1_000_000u;
        return v.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    public static byte[] AuthMessage(byte[] pcSpki, byte[] challenge, string nodeId) =>
        Concat(AuthLabel, Lp(pcSpki), Lp(challenge), Lp(Encoding.UTF8.GetBytes(nodeId)));

    /// <summary>ECDSA P-256 / SHA-256, IEEE P1363 (r‖s, 64 bytes).</summary>
    public static byte[] Sign(ECDsa key, byte[] message) => key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public static bool Verify(byte[] spki, byte[] message, byte[] signature)
    {
        if (signature.Length != 64) return false;
        try
        {
            using var k = ECDsa.Create();
            k.ImportSubjectPublicKeyInfo(spki, out int read);
            if (read != spki.Length || k.KeySize != 256) return false;
            return k.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException) { return false; }
    }

    /// <summary>True for a well-formed P-256 SubjectPublicKeyInfo.</summary>
    public static bool IsP256Spki(byte[] spki)
    {
        try
        {
            using var k = ECDsa.Create();
            k.ImportSubjectPublicKeyInfo(spki, out int read);
            return read == spki.Length && k.KeySize == 256 && k.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7";
        }
        catch (CryptographicException) { return false; }
    }

    public static string Hex(ReadOnlySpan<byte> b) => Convert.ToHexStringLower(b);

    /// <summary>Strict lowercase hex of exactly <paramref name="bytes"/> bytes, else null.</summary>
    public static byte[]? FromHex(string? s, int bytes)
    {
        if (s == null || s.Length != bytes * 2 || s.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f'))) return null;
        return Convert.FromHexString(s);
    }

    public static byte[]? FromB64(string? s, int maxBytes)
    {
        if (s == null || s.Length > (maxBytes + 2) / 3 * 4) return null;
        try { return Convert.FromBase64String(s); } catch (FormatException) { return null; }
    }
}
