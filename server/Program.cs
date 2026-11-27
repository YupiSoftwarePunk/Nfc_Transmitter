using Microsoft.AspNetCore.Mvc;
using OpenShare.Desktop.Infrastructure.Clipboard;
using OpenShare.Desktop.Infrastructure.Crypto;
using server.DTOs;
using server.Services;
using System.Security.Cryptography;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace server
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Ключи лучше брать из конфигурации/защищённого хранилища после сопряжения
            const string aesKeyB64 = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";
            const string hmacKeyB64 = "ZmVkY2JhOTg3NjU0MzIxMGZlZGNiYTk4NzY1NDMyMTA=";

            builder.Services.AddSingleton(_ => new NfcCryptoService(aesKeyB64, hmacKeyB64));
            builder.Services.AddSingleton<IClipboardService>(_ => ClipboardServiceFactory.Create());

            // В обработчике после расшифровки:
            

            var app = builder.Build();

            app.MapPost("/api/nfc/sync", async (
                [FromBody] EncryptedNfcEnvelope envelope,
                [FromHeader(Name = "X-Signature-Hmac-Sha256")] string? signature,
                NfcCryptoService crypto) =>
            {
                try
                {
                    DecryptedNfcPayload data = crypto.DecryptAndVerify(envelope, signature ?? string.Empty);

                    // Здесь передаём data.Clipboard в кроссплатформенный сервис буфера обмена
                    Console.WriteLine($"Tag: {data.TagUid} | Clipboard length: {data.Clipboard.Length}");
                    await clipboard.SetTextAsync(data.Clipboard, ct);

                    return Results.Ok(new { status = "ok" });
                }
                catch (CryptographicException ex)
                {
                    return Results.Unauthorized();
                }
                catch (Exception)
                {
                    return Results.BadRequest(new { error = "Invalid payload" });
                }
            });

            app.Run("https://0.0.0.0:5000");
        }
    }
}
