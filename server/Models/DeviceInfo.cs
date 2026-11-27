namespace OpenShareBridge.Models;

/// <summary>
/// Доверенное (спаренное) устройство.
/// </summary>
public sealed class DeviceInfo
{
    public required string DeviceId { get; set; }
    public required string Name { get; set; }
    public required string HmacKeyBase64 { get; set; }
    public required string AesKeyBase64 { get; set; }
    public DateTimeOffset PairedAt { get; set; } = DateTimeOffset.UtcNow;
}
