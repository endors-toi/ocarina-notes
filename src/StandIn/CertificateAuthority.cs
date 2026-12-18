using System.Collections.Concurrent;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;

namespace OcarinaNotes;

public sealed class CertificateAuthority
{
    public const string FallbackName = "*.srv.nintendo.net";
    const string Subject = "CN=Ocarina Notes Local Authority";

    readonly X509Certificate2 _root;
    readonly ConcurrentDictionary<string, Lazy<X509Certificate2>> _leaves = new(StringComparer.OrdinalIgnoreCase);

    CertificateAuthority(X509Certificate2 root) => _root = root;

    public static bool Exists => File.Exists(DataDir.CaDer) && File.Exists(DataDir.CaPfx);

    public static void Ensure(Logger log)
    {
        if (Exists)
            return;
        Directory.CreateDirectory(DataDir.Ca);
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(Subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        var now = DateTimeOffset.UtcNow;
        using var root = request.CreateSelfSigned(now.AddDays(-2), now.AddYears(10));
        File.WriteAllBytes(DataDir.CaPfx, root.Export(X509ContentType.Pkcs12));
        RestrictToCurrentUser(DataDir.CaPfx);
        File.WriteAllBytes(DataDir.CaDer, root.Export(X509ContentType.Cert));
        log.Write($"Created the local certificate authority ({root.Thumbprint})");
    }

    public static void RestrictToCurrentUser(string path)
    {
        var info = new FileInfo(path);
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        var user = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        info.SetAccessControl(security);
    }

    public static CertificateAuthority Load() =>
        new(X509CertificateLoader.LoadPkcs12FromFile(DataDir.CaPfx, null, X509KeyStorageFlags.Exportable));

    public X509Certificate2 For(string? name)
    {
        var host = string.IsNullOrWhiteSpace(name) ? FallbackName : name;
        return _leaves.GetOrAdd(host, h => new Lazy<X509Certificate2>(() => Issue(h))).Value;
    }

    X509Certificate2 Issue(string host)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(host);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(_root, true, false));
        var now = DateTimeOffset.UtcNow;
        var notBefore = now.AddDays(-1) < _root.NotBefore ? new DateTimeOffset(_root.NotBefore) : now.AddDays(-1);
        var notAfter = now.AddYears(1) > _root.NotAfter ? new DateTimeOffset(_root.NotAfter) : now.AddYears(1);
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        using var issued = request.Create(_root, notBefore, notAfter, serial);
        using var withKey = issued.CopyWithPrivateKey(key);
        return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12), null);
    }
}
