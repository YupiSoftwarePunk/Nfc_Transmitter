namespace OpenShareBridge.Models;

/// <summary>
/// Конфигурация приложения, сохраняемая в config.json.
/// </summary>
public sealed class AppConfig
{
    public int Port { get; set; } = 5000;
    public string? CertificatePath { get; set; }
    public string? CertificatePassword { get; set; }
    public List<DeviceInfo> TrustedDevices { get; set; } = [];
}
