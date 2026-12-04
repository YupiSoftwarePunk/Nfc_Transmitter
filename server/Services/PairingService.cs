using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using OpenShareBridge.Models;
using QRCoder;

namespace OpenShareBridge.Services;

/// <summary>
/// Управление процессом сопряжения устройств и крипто-контекстами клиентов.
/// Генерирует ключи и токен → формирует QR-код → подтверждает устройство → сохраняет в конфигурацию.
/// </summary>
public sealed class PairingService
{
    private const int AesKeySizeBytes = 32; // AES-256
    private const int HmacKeySizeBytes = 32; // HMAC-SHA256
    private const int PairingTokenSizeBytes = 16;
    private const int QrPixelsPerModule = 10;
    private static readonly TimeSpan TokenTtl = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions QrJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ConfigService _configService;
    private readonly ILogger<PairingService> _logger;
    private readonly ConcurrentDictionary<string, PendingPairing> _pending = new();

    private sealed record PendingPairing(
        string Ip,
        int Port,
        string PairingToken,
        string AesKeyBase64,
        string HmacKeyBase64,
        DateTimeOffset CreatedAt);

    public PairingService(ConfigService configService, ILogger<PairingService> logger)
    {
        _configService = configService;
        _logger = logger;
    }

    /// <summary>
    /// Инициирует сопряжение: генерирует пары ключей AES/HMAC и временный токен.
    /// </summary>
    public PairingQrData InitiatePairing(int serverPort)
    {
        CleanupExpiredTokens();

        byte[] aesKey = RandomNumberGenerator.GetBytes(AesKeySizeBytes);
        byte[] hmacKey = RandomNumberGenerator.GetBytes(HmacKeySizeBytes);
        byte[] tokenBytes = RandomNumberGenerator.GetBytes(PairingTokenSizeBytes);

        string aesKeyBase64 = Convert.ToBase64String(aesKey);
        string hmacKeyBase64 = Convert.ToBase64String(hmacKey);
        string token = Convert.ToBase64String(tokenBytes);

        CryptographicOperations.ZeroMemory(aesKey);
        CryptographicOperations.ZeroMemory(hmacKey);
        CryptographicOperations.ZeroMemory(tokenBytes);

        string ip = CertificateService.GetPrimaryLocalIp();

        _pending[token] = new PendingPairing(
            Ip: ip,
            Port: serverPort,
            PairingToken: token,
            AesKeyBase64: aesKeyBase64,
            HmacKeyBase64: hmacKeyBase64,
            CreatedAt: DateTimeOffset.UtcNow);

        _logger.LogInformation(
            "Pairing initiated. Ip={Ip}, Port={Port}, Token={Token}",
            ip,
            serverPort,
            token);

        return new PairingQrData(
            Ip: ip,
            Port: serverPort,
            PairingToken: token,
            AesKeyBase64: aesKeyBase64,
            HmacKeyBase64: hmacKeyBase64);
    }

    /// <summary>
    /// Возвращает PNG-QR-код для существующего токена сопряжения.
    /// Если токен не найден или просрочен — возвращает null.
    /// </summary>
    public byte[]? GenerateQrCodePngByToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        CleanupExpiredTokens();

        if (!_pending.TryGetValue(token, out PendingPairing? pending))
        {
            _logger.LogWarning("QR requested for unknown or expired token.");
            return null;
        }

        if (DateTimeOffset.UtcNow - pending.CreatedAt > TokenTtl)
        {
            _pending.TryRemove(token, out _);
            _logger.LogWarning("QR requested for expired token.");
            return null;
        }

        var qrData = new PairingQrData(
            Ip: pending.Ip,
            Port: pending.Port,
            PairingToken: pending.PairingToken,
            AesKeyBase64: pending.AesKeyBase64,
            HmacKeyBase64: pending.HmacKeyBase64);

        return GenerateQrCodePng(qrData);
    }

    /// <summary>
    /// Генерирует PNG-изображение QR-кода с JSON-payload для мобильного клиента.
    /// </summary>
    public byte[] GenerateQrCodePng(PairingQrData data)
    {
        string json = JsonSerializer.Serialize(data, QrJsonOptions);

        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(json, QRCodeGenerator.ECCLevel.M);
        using var qrCode = new PngByteQRCode(qrCodeData);

        return qrCode.GetGraphic(QrPixelsPerModule);
    }

    /// <summary>
    /// Завершает сопряжение: валидирует токен и добавляет устройство в список доверенных.
    /// </summary>
    public PairingResponse? CompletePairing(PairingRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.PairingToken))
        {
            _logger.LogWarning("Pairing failed: empty token.");
            return null;
        }

        if (!_pending.TryRemove(request.PairingToken, out PendingPairing? pending))
        {
            _logger.LogWarning("Pairing failed: invalid or already used token.");
            return null;
        }

        if (DateTimeOffset.UtcNow - pending.CreatedAt > TokenTtl)
        {
            _logger.LogWarning("Pairing failed: token expired.");
            return null;
        }

        string deviceName = string.IsNullOrWhiteSpace(request.DeviceName)
            ? "Android Device"
            : request.DeviceName.Trim();

        string deviceId = Guid.NewGuid().ToString("N");

        var device = new DeviceInfo
        {
            DeviceId = deviceId,
            Name = deviceName,
            AesKeyBase64 = pending.AesKeyBase64,
            HmacKeyBase64 = pending.HmacKeyBase64,
            PairedAt = DateTimeOffset.UtcNow
        };

        _configService.AddDevice(device);

        _logger.LogInformation(
            "Device paired successfully. Name={Name}, DeviceId={DeviceId}",
            device.Name,
            device.DeviceId);

        return new PairingResponse(DeviceId: deviceId, Status: "paired");
    }

    /// <summary>
    /// Создаёт крипто-сервис для конкретного доверенного устройства.
    /// </summary>
    public NfcCryptoService? GetCryptoForDevice(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return null;

        DeviceInfo? device = _configService.FindDevice(deviceId);
        if (device is null)
            return null;

        return new NfcCryptoService(device.AesKeyBase64, device.HmacKeyBase64);
    }

    /// <summary>
    /// Возвращает крипто-сервис первого доверенного устройства или тестовый fallback до первого сопряжения.
    /// </summary>
    public NfcCryptoService GetDefaultCrypto()
    {
        DeviceInfo? device = _configService.Config.TrustedDevices.FirstOrDefault();
        if (device is not null)
            return new NfcCryptoService(device.AesKeyBase64, device.HmacKeyBase64);

        return new NfcCryptoService(
            "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=",
            "ZmVkY2JhOTg3NjU0MzIxMGZlZGNiYTk4NzY1NDMyMTA=");
    }

    private void CleanupExpiredTokens()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (var pair in _pending)
        {
            if (now - pair.Value.CreatedAt > TokenTtl)
                _pending.TryRemove(pair.Key, out _);
        }
    }
}