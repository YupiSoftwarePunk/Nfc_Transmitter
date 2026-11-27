using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace OpenShareBridge.Services;

/// <summary>
/// Генерация самоподписного SSL-сертификата при первом запуске.
/// Сохраняет .pfx в каталог конфигурации.
/// </summary>
public static class CertificateService
{
    public static X509Certificate2 GetOrCreateCertificate(string configDir)
    {
        string pfxPath = Path.Combine(configDir, "openshare.pfx");
        const string password = "openshare-local";

        if (File.Exists(pfxPath))
        {
            return X509CertificateLoader.LoadPkcs12FromFile(pfxPath, password,
                X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet);
        }

        // Генерируем самоподписной сертификат
        using var rsa = RSA.Create(2048);

        var request = new CertificateRequest(
            "CN=OpenShareBridge Local Server",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        // Добавляем SAN (Subject Alternative Names) для работы на всех локальных IP
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddIpAddress(IPAddress.IPv6Loopback);

        // Добавляем все локальные IPv4
        foreach (var ip in GetLocalIpAddresses())
        {
            sanBuilder.AddIpAddress(ip);
        }

        request.CertificateExtensions.Add(sanBuilder.Build());
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));

        var cert = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(5));

        // Сохраняем на диск
        Directory.CreateDirectory(configDir);
        byte[] pfxBytes = cert.Export(X509ContentType.Pfx, password);
        File.WriteAllBytes(pfxPath, pfxBytes);

        return X509CertificateLoader.LoadPkcs12(pfxBytes, password,
            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.PersistKeySet);
    }

    public static IEnumerable<IPAddress> GetLocalIpAddresses()
    {
        var host = Dns.GetHostEntry(Dns.GetHostName());
        return host.AddressList
            .Where(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
    }

    /// <summary>
    /// Возвращает первый «реальный» локальный IPv4 (не 127.0.0.1).
    /// </summary>
    public static string GetPrimaryLocalIp()
    {
        var ip = GetLocalIpAddresses().FirstOrDefault();
        return ip?.ToString() ?? "127.0.0.1";
    }
}
