using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OcarinaNotes;

public sealed class TokenSigner
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    readonly ECDsa _key;
    readonly object _lock = new();

    TokenSigner(ECDsa key) => _key = key;

    public static TokenSigner Load(Logger log)
    {
        Directory.CreateDirectory(DataDir.Standin);
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (File.Exists(DataDir.SigningKey))
        {
            key.ImportPkcs8PrivateKey(File.ReadAllBytes(DataDir.SigningKey), out _);
            return new TokenSigner(key);
        }
        File.WriteAllBytes(DataDir.SigningKey, key.ExportPkcs8PrivateKey());
        CertificateAuthority.RestrictToCurrentUser(DataDir.SigningKey);
        log.Write("Created the token signing key (P-256)");
        return new TokenSigner(key);
    }

    public string Sign(object header, object payload)
    {
        var signingInput = Base64Url(JsonSerializer.SerializeToUtf8Bytes(header, Options)) + "." + Base64Url(JsonSerializer.SerializeToUtf8Bytes(payload, Options));
        byte[] signature;
        lock (_lock)
            signature = _key.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return signingInput + "." + Base64Url(signature);
    }

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
