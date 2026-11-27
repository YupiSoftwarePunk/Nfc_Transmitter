namespace OpenShareBridge.Models;

// ── Запрос от мобильного клиента (зашифрованный конверт) ──
public sealed record EncryptedNfcEnvelope(
    long Timestamp,
    string Iv,
    string Ciphertext
);

// ── Расшифрованное тело после AES-GCM ──
public sealed record DecryptedNfcPayload(
    string TagUid,
    string Clipboard,
    long Timestamp
);

// ── Данные для QR-кода сопряжения ──
public sealed record PairingQrData(
    string Ip,
    int Port,
    string PairingToken,
    string AesKeyBase64,
    string HmacKeyBase64
);

// ── Запрос на завершение сопряжения от мобильного клиента ──
public sealed record PairingRequest(
    string PairingToken,
    string DeviceName
);

// ── Ответ на сопряжение ──
public sealed record PairingResponse(
    string DeviceId,
    string Status
);

// ── Ответ /api/clipboard (ПК → телефон) ──
public sealed record ClipboardResponse(
    string Text,
    long Timestamp
);
