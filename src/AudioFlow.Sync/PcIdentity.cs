using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AudioFlow.Sync;

/// <summary>
/// The PC's long-term identity: one ECDSA P-256 key, used as the TLS certificate key. Phones pin SHA-256(spki).
/// The private key is exported as PKCS#8; the caller decides how to protect it at rest (the Windows app uses DPAPI).
/// </summary>
public sealed class PcIdentity : IDisposable
{
    public ECDsa Key { get; }
    public byte[] Spki { get; }
    public X509Certificate2 Certificate { get; }

    private PcIdentity(ECDsa key)
    {
        Key = key;
        Spki = key.ExportSubjectPublicKeyInfo();
        Certificate = CreateCertificate(key);
    }

    public static PcIdentity Create() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    public static PcIdentity FromPkcs8(byte[] pkcs8)
    {
        var k = ECDsa.Create();
        k.ImportPkcs8PrivateKey(pkcs8, out _);
        if (k.KeySize != 256) { k.Dispose(); throw new CryptographicException("identity key must be P-256"); }
        return new PcIdentity(k);
    }

    public byte[] ExportPkcs8() => Key.ExportPkcs8PrivateKey();

    public byte[] SpkiHash => SHA256.HashData(Spki);

    private static X509Certificate2 CreateCertificate(ECDsa key)
    {
        var req = new CertificateRequest("CN=AudioFlow PC", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(20));
        // SChannel (Windows TLS) cannot use an ephemeral in-memory key: round-trip through PKCS#12 so the key is usable.
        var pfx = cert.Export(X509ContentType.Pkcs12);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
    }

    public void Dispose() { Certificate.Dispose(); Key.Dispose(); }
}
