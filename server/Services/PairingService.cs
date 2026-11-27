using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using OpenShareBridge.Models;
using QRCoder;

namespace OpenShareBridge.Services;

/// <summary>
/// Управление процессом сопряжения устройств.
/// Генерирует токен + ключи → QR-код → клиент подтверждает → устройство доверено.
/// </summary>
public sealed class PairingService
{
    private readonly ConfigService _configService;
    private readonly ILogger<PairingService> _logger;

    // Активные ожидающие сопряжения (токен → сгенерированные ключи)
    private readonly ConcurrentDictionary<string, PendingPairing> _pending = new();

    private record PendingPairing(
        string AesKeyBase64,
        string HmacKeyBase64,
        DateTimeOffset CreatedAt);

    public PairingService(ConfigService configService, ILogger<PairingService> logger)
    {
        _configService = configService;
        _logger = logger;
    }

    /// <summary>
    /// Инициирует сопряжение: генерирует ключи и возвращает данные для QR-кода.
    /// </summary>
    public PairingQrData InitiatePairing(int serverPort)
    {
        // Генерируем случайные ключи для нового устройства
        byte[] aesKey = RandomNumberGenerator.GetBytes(32); // AES-256
        byte[] hmacKey = RandomNumberGenerator.GetBytes(32); // HMAC-SHA256

        string aesKeyB64 = Convert.ToBase64String(aesKey);
        string hmacKeyB64 = Convert.ToBase64String(hmacKey);
        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

        _pending[token] = new PendingPairing(aesKeyB64, hmacKeyB64, DateTimeOffset.UtcNow);

        string ip = CertificateService.GetPrimaryLocalIp();

        _logger.LogInformation("Pairing initiated. IP={Ip}, Port={Port}, Token={Token}", ip, serverPort, token);

        return new PairingQrData(
            Ip: ip,
            Port: serverPort,
            PairingToken: token,
            AesKeyBase64: aesKeyB64,
            HmacKeyBase64: hmacKeyB64
        );
    }

    /// <summary>
    /// Генерирует PNG-изображение QR-кода с данными сопряжения.
    /// </summary>
    public byte[] GenerateQrCodePng(PairingQrData data)
    {
        string json = JsonSerializer.Serialize(data);

        using var qrGenerator = new QRCodeGenerator();
        using var qrCodeData = qrGenerator.CreateQrCode(json, QRCodeGenerator.ECCLevel.M);
        using var qrCode = new PngByteQRCode(qrCodeData);

        return qrCode.GetGraphic(10);
    }

    /// <summary>
    /// Завершает сопряжение: проверяет токен и сохраняет устройство как доверенное.
    /// </summary>
    public PairingResponse? CompletePairing(PairingRequest request)
    {
        if (!_pending.TryRemove(request.PairingToken, out var pending))
        {
            _logger.LogWarning("Invalid or expired pairing token.");
            return null;
        }

        // Проверяем что токен не просрочен (5 минут)
        if (DateTimeOffset.UtcNow - pending.CreatedAt > TimeSpan.FromMinutes(5))
        {
            _logger.LogWarning("Pairing token expired.");
            return null;
        }

        string deviceId = Guid.NewGuid().ToString("N");

        var device = new DeviceInfo
        {
            DeviceId = deviceId,
            Name = request.DeviceName,
            AesKeyBase64 = pending.AesKeyBase64,
            HmacKeyBase64 = pending.HmacKeyBase64,
            PairedAt = DateTimeOffset.UtcNow
        };

        _configService.AddDevice(device);
        _logger.LogInformation("Device paired: {Name} ({Id})", device.Name, device.DeviceId);

        return new PairingResponse(deviceId, "paired");
    }

    /// <summary>
    /// Создаёт NfcCryptoService для конкретного устройства.
    /// </summary>
    public NfcCryptoService? GetCryptoForDevice(string deviceId)
    {
        var device = _configService.FindDevice(deviceId);
        if (device is null) return null;
        return new NfcCryptoService(device.AesKeyBase64, device.HmacKeyBase64);
    }

    /// <summary>
    /// Возвращает «дефолтный» NfcCryptoService (когда используется общий ключ без device routing).
    /// </summary>
    public NfcCryptoService GetDefaultCrypto()
    {
        var cfg = _configService.Config;
        var device = cfg.TrustedDevices.FirstOrDefault();
        if (device is not null)
            return new NfcCryptoService(device.AesKeyBase64, device.HmacKeyBase64);

        // Fallback на hardcoded ключи для тестирования (до первого сопряжения)
        return new NfcCryptoService(
            "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=",
            "ZmVkY2JhOTg3NjU0MzIxMGZlZGNiYTk4NzY1NDMyMTA=");
    }
}
