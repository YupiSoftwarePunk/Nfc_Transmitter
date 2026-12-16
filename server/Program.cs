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
        int publicPort = int.TryParse(Environment.GetEnvironmentVariable("OPENSHARE_HOST_PORT"), out var envPort) && envPort > 0
            ? envPort
            : port;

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
        if (OperatingSystem.IsWindows())
        {
            builder.Services.AddHostedService<WindowsTrayService>();
        }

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
                  <meta name="viewport" content="width=device-width, initial-scale=1" />
                  <title>OpenShareBridge — Сопряжение</title>
                  <style>
                    body {
                      font-family: system-ui, -apple-system, sans-serif;
                      display: grid;
                      place-items: center;
                      min-height: 100vh;
                      margin: 0;
                      background: #111111;
                      color: #f3f4f6;
                    }
                    .card {
                      text-align: center;
                      padding: 28px;
                      border: 2px solid #f5b902;
                      border-radius: 12px;
                      background: #1a1a1a;
                      max-width: 360px;
                      width: 100%;
                    }
                    h2 {
                      margin: 0 0 8px;
                      font-size: 20px;
                    }
                    .meta {
                      margin: 0 0 18px;
                      font-size: 13px;
                      color: #d1d5db;
                      word-break: break-all;
                    }
                    .status {
                      margin: 14px 0 0;
                      padding: 10px 12px;
                      border-radius: 8px;
                      font-size: 13px;
                      font-weight: 600;
                      background: #242424;
                      color: #e5e7eb;
                      border: 1px solid #374151;
                    }
                    .status--connected {
                      background: #162a14;
                      color: #a3ff00;
                      border-color: #a3ff00;
                    }
                    img {
                      width: 256px;
                      height: 256px;
                      background: #ffffff;
                      padding: 10px;
                      border-radius: 8px;
                      display: block;
                      margin: 0 auto;
                    }
                    button {
                      margin-top: 16px;
                      padding: 10px 18px;
                      border: 2px solid #111111;
                      border-radius: 8px;
                      background: #f5b902;
                      color: #111111;
                      font-weight: 700;
                      cursor: pointer;
                    }
                    button:hover {
                      filter: brightness(1.05);
                    }
                  </style>
                </head>
                <body>
                  <div class="card">
                    <h2>Сопряжение устройства</h2>
                    <p id="endpoint" class="meta">Загрузка данных...</p>
                    <img id="qr" alt="QR-код сопряжения" />
                    <p id="token" class="meta"></p>
                    <div id="status" class="status">Ожидание сканирования QR-кода...</div>
                    <button id="refresh" type="button">Обновить QR-код</button>
                  </div>
                  <script>
                    const POLL_INTERVAL_MS = 2000;
                    let currentObjectUrl = null;
                    let pollTimerId = null;
                    let knownDeviceIds = new Set();

                    function stopPolling() {
                      if (pollTimerId !== null) {
                        clearInterval(pollTimerId);
                        pollTimerId = null;
                      }
                    }

                    function setStatus(text, isConnected = false) {
                      const statusEl = document.getElementById('status');
                      statusEl.textContent = text;
                      statusEl.classList.toggle('status--connected', isConnected);
                    }

                    async function fetchDevices() {
                      const res = await fetch('/api/devices', { cache: 'no-store' });
                      if (!res.ok) return null;
                      return await res.json();
                    }

                    async function checkPairingStatus() {
                      try {
                        const devices = await fetchDevices();
                        if (!Array.isArray(devices)) return;

                        const newDevice = devices.find(d => !knownDeviceIds.has(d.deviceId));
                        if (newDevice) {
                          devices.forEach(d => knownDeviceIds.add(d.deviceId));
                          stopPolling();
                          setStatus(
                            `Подключено: ${newDevice.name} (${newDevice.deviceId.slice(0, 8)}...)`,
                            true
                          );
                        }
                      } catch {
                        // Игнорируем кратковременные сетевые сбои во время опроса
                      }
                    }

                    async function loadPairingQr() {
                      stopPolling();

                      const endpointEl = document.getElementById('endpoint');
                      const tokenEl = document.getElementById('token');
                      const qrEl = document.getElementById('qr');

                      endpointEl.textContent = 'Инициализация сессии...';
                      tokenEl.textContent = '';
                      setStatus('Подготовка сессии сопряжения...', false);

                      try {
                        const initialDevices = await fetchDevices();
                        knownDeviceIds = new Set(
                          Array.isArray(initialDevices) ? initialDevices.map(d => d.deviceId) : []
                        );

                        const initRes = await fetch('/api/pairing/init', { cache: 'no-store' });
                        if (!initRes.ok) {
                          endpointEl.textContent = 'Ошибка инициализации сопряжения';
                          setStatus('Не удалось создать сессию', false);
                          return;
                        }

                        const data = await initRes.json();
                        endpointEl.textContent = `https://${data.ip}:${data.port}`;
                        tokenEl.textContent = `Token: ${data.pairingToken}`;

                        const qrUrl = `/api/pairing/qr?token=${encodeURIComponent(data.pairingToken)}`;
                        const qrRes = await fetch(qrUrl, { cache: 'no-store' });
                        if (!qrRes.ok) {
                          endpointEl.textContent = 'Ошибка генерации QR-кода';
                          setStatus('Не удалось сгенерировать QR-код', false);
                          return;
                        }

                        const blob = await qrRes.blob();
                        if (currentObjectUrl) {
                          URL.revokeObjectURL(currentObjectUrl);
                        }
                        currentObjectUrl = URL.createObjectURL(blob);
                        qrEl.src = currentObjectUrl;

                        setStatus('Ожидание сканирования QR-кода...', false);
                        pollTimerId = setInterval(checkPairingStatus, POLL_INTERVAL_MS);
                      } catch {
                        endpointEl.textContent = 'Ошибка соединения с сервером';
                        setStatus('Сервер недоступен', false);
                      }
                    }

                    window.addEventListener('beforeunload', stopPolling);
                    document.getElementById('refresh').addEventListener('click', loadPairingQr);
                    loadPairingQr();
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
            var qrData = pairing.InitiatePairing(publicPort);
            byte[] pngBytes = pairing.GenerateQrCodePng(qrData);
            logger.LogInformation("QR code generated for pairing.");
            return Results.File(pngBytes, "image/png", "pairing-qr.png");
        });

        // 3. PAIRING INIT (JSON)
        app.MapGet("/api/pairing/init", (PairingService pairing) =>
        {
            var qrData = pairing.InitiatePairing(publicPort);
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
                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    return Results.Json(new { error = "Missing X-Device-Id header" }, statusCode: 401);
                }

                NfcCryptoService? crypto = pairing.GetCryptoForDevice(deviceId);
                if (crypto is null)
                {
                    return Results.Json(new { error = "Unknown device" }, statusCode: 401);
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

        // 6. CLIPBOARD GET (localhost or paired device)
        app.MapGet("/api/clipboard", async (
            HttpContext http,
            [FromHeader(Name = "X-Device-Id")] string? deviceId,
            PairingService pairing,
            IClipboardService clipboard,
            CancellationToken ct) =>
        {
            bool isLocal = http.Connection.RemoteIpAddress is { } remoteIp && System.Net.IPAddress.IsLoopback(remoteIp);
            bool isPairedDevice = !string.IsNullOrWhiteSpace(deviceId) && pairing.GetCryptoForDevice(deviceId) is not null;
            if (!isLocal && !isPairedDevice)
                return Results.StatusCode(403);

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

        // 7. CLIPBOARD SET (localhost only)
        app.MapPost("/api/clipboard", async (
            HttpContext http,
            [FromBody] ClipboardResponse payload,
            IClipboardService clipboard,
            CancellationToken ct) =>
        {
            if (http.Connection.RemoteIpAddress is { } remoteIp && !System.Net.IPAddress.IsLoopback(remoteIp))
                return Results.StatusCode(403);

            await clipboard.SetTextAsync(payload.Text, ct);
            return Results.Ok(new { status = "ok" });
        });

        // 8. DEVICES LIST (localhost only)
        app.MapGet("/api/devices", (HttpContext http, ConfigService config) =>
        {
            if (http.Connection.RemoteIpAddress is { } remoteIp && !System.Net.IPAddress.IsLoopback(remoteIp))
                return Results.StatusCode(403);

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