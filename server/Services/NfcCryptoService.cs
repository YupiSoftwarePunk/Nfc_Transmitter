using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace server.DTOs
{
    public sealed record EncryptedNfcEnvelope(
        long Timestamp,
        string Iv,
        string Ciphertext
    );

    public sealed record DecryptedNfcPayload(
        string TagUid,
        string Clipboard,
        long Timestamp
    );

    public sealed class NfcCryptoService
    {
        private const int GcmNonceSizeBytes = 12;
        private const int GcmTagSizeBytes = 16;
        private const long MaxClockSkewMs = 30_000;

        private readonly byte[] _aesKey;
        private readonly byte[] _hmacKey;

        public NfcCryptoService(string aesKeyBase64, string hmacKeyBase64)
        {
            _aesKey = Convert.FromBase64String(aesKeyBase64);
            _hmacKey = Convert.FromBase64String(hmacKeyBase64);

            if (_aesKey.Length != 32)
            {
                throw new ArgumentException("AES-256 key must be exactly 32 bytes.", nameof(aesKeyBase64));
            }

            if (_hmacKey.Length == 0)
            {
                throw new ArgumentException("HMAC key must not be empty.", nameof(hmacKeyBase64));
            }
        }

        public DecryptedNfcPayload DecryptAndVerify(EncryptedNfcEnvelope envelope, string signatureBase64)
        {
            if (string.IsNullOrWhiteSpace(signatureBase64))
            {
                throw new CryptographicException("Missing HMAC signature header.");
            }

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (Math.Abs(nowMs - envelope.Timestamp) > MaxClockSkewMs)
            {
                throw new CryptographicException("Timestamp outside allowed skew window.");
            }

            string signingData = $"{envelope.Timestamp}.{envelope.Iv}.{envelope.Ciphertext}";
            byte[] signingBytes = Encoding.UTF8.GetBytes(signingData);
            byte[] expectedHmac = HMACSHA256.HashData(_hmacKey, signingBytes);

            byte[] providedHmac;
            try
            {
                providedHmac = Convert.FromBase64String(signatureBase64);
            }
            catch (FormatException ex)
            {
                throw new CryptographicException("Invalid Base64 in HMAC signature.", ex);
            }

            if (!CryptographicOperations.FixedTimeEquals(expectedHmac, providedHmac))
            {
                throw new CryptographicException("Invalid HMAC-SHA256 signature.");
            }

            byte[] nonce = Convert.FromBase64String(envelope.Iv);
            byte[] cipherAndTag = Convert.FromBase64String(envelope.Ciphertext);

            if (nonce.Length != GcmNonceSizeBytes)
            {
                throw new CryptographicException("Invalid GCM nonce length.");
            }

            if (cipherAndTag.Length < GcmTagSizeBytes)
            {
                throw new CryptographicException("Ciphertext is shorter than GCM tag.");
            }

            int cipherLength = cipherAndTag.Length - GcmTagSizeBytes;
            ReadOnlySpan<byte> ciphertextSpan = cipherAndTag.AsSpan(0, cipherLength);
            ReadOnlySpan<byte> tagSpan = cipherAndTag.AsSpan(cipherLength, GcmTagSizeBytes);
            byte[] plaintextBytes = new byte[cipherLength];

            using var aesGcm = new AesGcm(_aesKey, GcmTagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertextSpan, tagSpan, plaintextBytes);

            string json = Encoding.UTF8.GetString(plaintextBytes);
            CryptographicOperations.ZeroMemory(plaintextBytes);

            var payload = JsonSerializer.Deserialize<DecryptedNfcPayload>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
            );

            return payload ?? throw new CryptographicException("Failed to deserialize decrypted payload.");
        }
    }
}
