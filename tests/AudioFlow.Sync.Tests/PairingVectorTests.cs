using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AudioFlow.Sync;

namespace AudioFlow.Sync.Tests;

/// <summary>protocol/fixtures/pairing_vectors.json: the same numbers must come out of C# and Kotlin.</summary>
[TestClass]
public sealed class PairingVectorTests
{
    internal static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "AudioFlow.slnx"))) d = d.Parent;
        return d!.FullName;
    }

    private static string VectorPath => Path.Combine(Root(), "protocol", "fixtures", "pairing_vectors.json");
    private static byte[] H(JsonNode n) => Convert.FromHexString((string)n!);
    private static byte[] B(JsonNode n) => Convert.FromBase64String((string)n!);

    /// <summary>Run once with AUDIOFLOW_WRITE_PAIRING_VECTORS=1 to (re)create the file from fresh keys.</summary>
    [TestMethod]
    public void WriteVectorsIfAsked()
    {
        if (Environment.GetEnvironmentVariable("AUDIOFLOW_WRITE_PAIRING_VECTORS") != "1") return;
        using var pc = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var phone = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] nC = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        byte[] nP = Enumerable.Range(0, 32).Select(i => (byte)(255 - i)).ToArray();
        byte[] challenge = Enumerable.Range(0, 32).Select(i => (byte)(i * 7)).ToArray();
        const string node = "ph-0123456789ab";
        var pcSpki = pc.ExportSubjectPublicKeyInfo();
        var phoneSpki = phone.ExportSubjectPublicKeyInfo();
        var auth = PairingCrypto.AuthMessage(pcSpki, challenge, node);
        var o = new JsonObject
        {
            ["comment"] = "protocol/PAIRING.md test vectors. Keys are test-only. Regenerate with AUDIOFLOW_WRITE_PAIRING_VECTORS=1 (tests/AudioFlow.Sync.Tests).",
            ["pc_spki_b64"] = Convert.ToBase64String(pcSpki),
            ["phone_spki_b64"] = Convert.ToBase64String(phoneSpki),
            ["phone_pkcs8_b64"] = Convert.ToBase64String(phone.ExportPkcs8PrivateKey()),
            ["pc_nonce_hex"] = Convert.ToHexStringLower(nC),
            ["phone_nonce_hex"] = Convert.ToHexStringLower(nP),
            ["commit_hex"] = Convert.ToHexStringLower(PairingCrypto.Commit(phoneSpki, nP)),
            ["sas"] = PairingCrypto.Sas(pcSpki, phoneSpki, nC, nP),
            ["node_id"] = node,
            ["challenge_hex"] = Convert.ToHexStringLower(challenge),
            ["auth_message_hex"] = Convert.ToHexStringLower(auth),
            ["auth_signature_b64"] = Convert.ToBase64String(PairingCrypto.Sign(phone, auth)),
            ["pc_spki_sha256_hex"] = Convert.ToHexStringLower(SHA256.HashData(pcSpki)),
            ["lp_examples"] = new JsonArray(
                new JsonObject { ["in_hex"] = "", ["out_hex"] = "0000" },
                new JsonObject { ["in_hex"] = "ab", ["out_hex"] = "0001ab" },
                new JsonObject { ["in_hex"] = new string('c', 600), ["out_hex"] = "012c" + new string('c', 600) }),
        };
        File.WriteAllText(VectorPath, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
    }

    [TestMethod]
    public void VectorsMatch()
    {
        var v = JsonNode.Parse(File.ReadAllText(VectorPath))!;
        var pcSpki = B(v["pc_spki_b64"]!); var phoneSpki = B(v["phone_spki_b64"]!);
        var nC = H(v["pc_nonce_hex"]!); var nP = H(v["phone_nonce_hex"]!);

        Assert.AreEqual((string)v["commit_hex"]!, PairingCrypto.Hex(PairingCrypto.Commit(phoneSpki, nP)));
        Assert.IsTrue(PairingCrypto.CommitMatches(H(v["commit_hex"]!), phoneSpki, nP));
        Assert.IsFalse(PairingCrypto.CommitMatches(H(v["commit_hex"]!), phoneSpki, nC), "wrong nonce must not match");
        Assert.AreEqual((string)v["sas"]!, PairingCrypto.Sas(pcSpki, phoneSpki, nC, nP));
        Assert.AreEqual(6, ((string)v["sas"]!).Length);

        var auth = PairingCrypto.AuthMessage(pcSpki, H(v["challenge_hex"]!), (string)v["node_id"]!);
        Assert.AreEqual((string)v["auth_message_hex"]!, PairingCrypto.Hex(auth));
        Assert.IsTrue(PairingCrypto.Verify(phoneSpki, auth, B(v["auth_signature_b64"]!)));
        Assert.AreEqual((string)v["pc_spki_sha256_hex"]!, PairingCrypto.Hex(SHA256.HashData(pcSpki)));

        // A fresh signature with the vector key must verify too (signatures are randomised, so not compared byte for byte).
        using var phone = ECDsa.Create();
        phone.ImportPkcs8PrivateKey(B(v["phone_pkcs8_b64"]!), out _);
        Assert.IsTrue(PairingCrypto.Verify(phoneSpki, auth, PairingCrypto.Sign(phone, auth)));

        foreach (var e in v["lp_examples"]!.AsArray())
            Assert.AreEqual((string)e!["out_hex"]!, PairingCrypto.Hex(PairingCrypto.Lp(Convert.FromHexString((string)e["in_hex"]!))));
    }

    [TestMethod]
    public void TamperedInputsAreRejected()
    {
        var v = JsonNode.Parse(File.ReadAllText(VectorPath))!;
        var phoneSpki = B(v["phone_spki_b64"]!); var pcSpki = B(v["pc_spki_b64"]!);
        var auth = H(v["auth_message_hex"]!);
        var sig = B(v["auth_signature_b64"]!);
        var bad = (byte[])sig.Clone(); bad[10] ^= 1;
        Assert.IsFalse(PairingCrypto.Verify(phoneSpki, auth, bad));
        Assert.IsFalse(PairingCrypto.Verify(pcSpki, auth, sig), "another key");
        Assert.IsFalse(PairingCrypto.Verify(phoneSpki, auth, sig[..63]));
        Assert.IsFalse(PairingCrypto.IsP256Spki([1, 2, 3]));
        Assert.IsTrue(PairingCrypto.IsP256Spki(phoneSpki));
        Assert.IsNull(PairingCrypto.FromHex("ABCD", 2), "uppercase hex is not accepted");
        Assert.IsNull(PairingCrypto.FromHex("abc", 2));
        // the SAS changes when any input changes (a MITM must give each side a different key)
        var nC = H(v["pc_nonce_hex"]!); var nP = H(v["phone_nonce_hex"]!);
        Assert.AreNotEqual(PairingCrypto.Sas(pcSpki, phoneSpki, nC, nP), PairingCrypto.Sas(phoneSpki, phoneSpki, nC, nP));
    }
}
