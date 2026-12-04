using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using OpenShareBridge.Models;
using OpenShareBridge.Services;

namespace OpenShareBridge;

public class Program
{
    public static void Main(string[] args)
    {
        string configDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenShareBridge");
        Directory.CreateDirectory(configDir);

        var certificate = CertificateService.GetOrCreateCertificate(configDir);
        Console.WriteLine($"[OpenShare] Certificate thumbprint: {certificate.Thumbprint}");

        var configService = new ConfigService(configDir);
        int port = configService.Config.Port;

        var builder = WebApplication.CreateBuilder(args);

        builder.Host.UseWindowsService(options =>
        {
            options.ServiceName = "OpenShareBridge";
        });

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenAnyIP(port, listenOptions =>
            {
                listenOptions.UseHttps(certificate);
                listenOptions.Protocols = HttpProtocols.Http1AndHttp2;
            });
        });

        builder.Services.AddSingleton(configService);
        builder.Services.AddSingleton<IClipboardService>(_ => ClipboardServiceFactory.Create());
        builder.Services.AddSingleton<PairingService>();

        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();

        var app = builder.Build();

        var logger = app.Services.GetRequiredService<ILogger<Program>>();
        string localIp = CertificateService.GetPrimaryLocalIp();
        logger.LogInformation("OpenShareBridge starting on https://{Ip}:{Port}", localIp, port);

        // 0. PAIRING WEB PAGE
        app.MapGet("/pairing", () =>
        {
            const string html = """
                <!doctype html>
                <html lang="ru">
                <head>
                <meta charset="utf-8" />
                <title>OpenShareBridge — Сопряжение</title>
                <style>
                    body { font-family: sans-serif; display: grid; place-items: center; min-height: 100vh; margin: 0; background: #111; color: #eee; }
                    .card { text-align: center; padding: 24px; border: 2px solid #f5b902; border-radius: 12px; background: #1a1a1a; }
                    img { width: 260px; height: 260px; background: #fff; padding: 8px; border-radius: 8px; }
                    button { margin-top: 16px; padding: 10px 18px; cursor: pointer; font-weight: 600; }
                </style>
                </head>
                <body>
                <div class="card">
                    <h2>Сопряжение устройства</h2>
                    <p id="info">Загрузка QR-кода...</p>
                    <img id="qr" alt="QR Code" />
                    <div><button id="refresh" type="button">Обновить QR-код</button></div>
                </div>
                <script>
                    async function loadQr() {
                    const res = await fetch('/api/pairing/init');
                    const data = await res.json();
                    document.getElementById('info').textContent = `${data.ip}:${data.port}`;
                    const qrRes = await fetch('/api/pairing/qr', {
                        method: 'POST',
                        headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify(data)
                    });
                    const blob = await qrRes.blob();
                    document.getElementById('qr').src = URL.createObjectURL(blob);
                    }
                    document.getElementById('refresh').addEventListener('click', loadQr);
                    loadQr();
                </script>
                </body>
                </html>
                """;
            return Results.Content(html, "text/html; charset=utf-8");
        });

        // 1. HEALTH CHECK
        app.MapGet("/api/health", () => Results.Ok(new
        {
            status = "ok",
            server = "OpenShareBridge",
            timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        }));

        // 2. PAIRING QR (PNG image)
        app.MapGet("/api/pairing/qr", (PairingService pairing) =>
        {
            var qrData = pairing.InitiatePairing(port);
            byte[] pngBytes = pairing.GenerateQrCodePng(qrData);
            logger.LogInformation("QR code generated for pairing.");
            return Results.File(pngBytes, "image/png", "pairing-qr.png");
        });

        // 3. PAIRING INIT (JSON)
        app.MapGet("/api/pairing/init", (PairingService pairing) =>
        {
            var qrData = pairing.InitiatePairing(port);
            return Results.Ok(qrData);
        });

        // 4. PAIRING COMPLETE
        app.MapPost("/api/pairing/complete", (
            [FromBody] PairingRequest request,
            PairingService pairing) =>
        {
            var result = pairing.CompletePairing(request);
            if (result is null)
                return Results.BadRequest(new { error = "Invalid or expired pairing token." });
            return Results.Ok(result);
        });

        // 5. NFC SYNC
        app.MapPost("/api/nfc/sync", async (
            [FromBody] EncryptedNfcEnvelope envelope,
            [FromHeader(Name = "X-Signature-Hmac-Sha256")] string? signature,
            [FromHeader(Name = "X-Device-Id")] string? deviceId,
            IClipboardService clipboard,
            PairingService pairing,
            CancellationToken ct) =>
        {
            try
            {
                NfcCryptoService crypto;
                if (!string.IsNullOrEmpty(deviceId))
                {
                    crypto = pairing.GetCryptoForDevice(deviceId)
                        ?? pairing.GetDefaultCrypto();
                }
                else
                {
                    crypto = pairing.GetDefaultCrypto();
                }

                DecryptedNfcPayload data = crypto.DecryptAndVerify(envelope, signature ?? string.Empty);

                logger.LogInformation("NFC sync received. Tag={Tag}, ClipLen={Len}",
                    data.TagUid, data.Clipboard.Length);

                await clipboard.SetTextAsync(data.Clipboard, ct);

                return Results.Ok(new { status = "ok", clipboardLength = data.Clipboard.Length });
            }
            catch (CryptographicException ex)
            {
                logger.LogWarning("Crypto error: {Msg}", ex.Message);
                return Results.Json(new { error = "Authentication failed" }, statusCode: 401);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to process NFC sync");
                return Results.BadRequest(new { error = "Invalid payload" });
            }
        });

        // 6. CLIPBOARD GET
        app.MapGet("/api/clipboard", async (
            IClipboardService clipboard,
            CancellationToken ct) =>
        {
            try
            {
                string text = await clipboard.GetTextAsync(ct);
                return Results.Ok(new ClipboardResponse(
                    Text: text,
                    Timestamp: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                ));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to read clipboard");
                return Results.StatusCode(500);
            }
        });

        // 7. CLIPBOARD SET
        app.MapPost("/api/clipboard", async (
            [FromBody] ClipboardResponse payload,
            IClipboardService clipboard,
            CancellationToken ct) =>
        {
            await clipboard.SetTextAsync(payload.Text, ct);
            return Results.Ok(new { status = "ok" });
        });

        // 8. DEVICES LIST
        app.MapGet("/api/devices", (ConfigService config) =>
        {
            var devices = config.Config.TrustedDevices.Select(d => new
            {
                d.DeviceId,
                d.Name,
                d.PairedAt
            });
            return Results.Ok(devices);
        });

        app.Run();
    }
}