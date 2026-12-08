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
    private const string CertificatePassword = "openshare-local";
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    private const X509KeyStorageFlags KeyFlags =
        X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable;

    public static X509Certificate2 GetOrCreateCertificate(string configDir)
    {
        Directory.CreateDirectory(configDir);
        string pfxPath = Path.Combine(configDir, "openshare.pfx");

        if (File.Exists(pfxPath))
        {
            var existing = LoadPfx(pfxPath);
            if (existing.HasPrivateKey)
                return existing;

            existing.Dispose();
        }

        using var rsa = RSA.Create(2048);

        var request = new CertificateRequest(
            "CN=OpenShareBridge Local Server",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddIpAddress(IPAddress.IPv6Loopback);

        foreach (var ip in GetLocalIpAddresses())
        {
            sanBuilder.AddIpAddress(ip);
        }

        request.CertificateExtensions.Add(sanBuilder.Build());
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
                critical: true));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension(
                [new Oid(ServerAuthOid, "Server Authentication")],
                critical: false));

        using var selfSigned = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddYears(5));

        byte[] pfxBytes = selfSigned.Export(X509ContentType.Pfx, CertificatePassword);
        File.WriteAllBytes(pfxPath, pfxBytes);

        return X509CertificateLoader.LoadPkcs12(pfxBytes, CertificatePassword, KeyFlags);
    }

    private static X509Certificate2 LoadPfx(string pfxPath)
    {
        return X509CertificateLoader.LoadPkcs12FromFile(pfxPath, CertificatePassword, KeyFlags);
    }

    public static IEnumerable<IPAddress> GetLocalIpAddresses()
    {
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            return host.AddressList
                .Where(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
        }
        catch
        {
            return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni => ni.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .SelectMany(ni => ni.GetIPProperties().UnicastAddresses)
                .Select(ua => ua.Address)
                .Where(ip => ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                .ToList();
        }
    }

    /// <summary>
    /// Возвращает первый локальный IPv4 (предпочитая не loopback).
    /// </summary>
    public static string GetPrimaryLocalIp()
    {
        var envIp = Environment.GetEnvironmentVariable("OPENSHARE_HOST_IP");
        if (!string.IsNullOrWhiteSpace(envIp))
            return envIp.Trim();

        var ip = GetLocalIpAddresses()
            .FirstOrDefault(addr => !IPAddress.IsLoopback(addr))
            ?? GetLocalIpAddresses().FirstOrDefault();

        return ip?.ToString() ?? "127.0.0.1";
    }
}