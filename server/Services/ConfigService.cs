using System.Text.Json;
using OpenShareBridge.Models;

namespace OpenShareBridge.Services;

/// <summary>
/// Управление конфигурацией: хранение доверенных устройств и настроек в config.json.
/// </summary>
public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _configPath;
    private readonly object _lock = new();
    private AppConfig _config;

    public ConfigService(string configDir)
    {
        Directory.CreateDirectory(configDir);
        _configPath = Path.Combine(configDir, "config.json");
        _config = Load();
    }

    public AppConfig Config
    {
        get { lock (_lock) return _config; }
    }

    public void Save()
    {
        lock (_lock)
        {
            string json = JsonSerializer.Serialize(_config, JsonOpts);
            File.WriteAllText(_configPath, json);
        }
    }

    public DeviceInfo? FindDevice(string deviceId)
    {
        lock (_lock)
        {
            return _config.TrustedDevices.FirstOrDefault(d => d.DeviceId == deviceId);
        }
    }

    public void AddDevice(DeviceInfo device)
    {
        lock (_lock)
        {
            // Удаляем старую запись если устройство уже было сопряжено
            _config.TrustedDevices.RemoveAll(d => d.DeviceId == device.DeviceId);
            _config.TrustedDevices.Add(device);
        }
        Save();
    }

    private AppConfig Load()
    {
        if (!File.Exists(_configPath))
        {
            var defaultCfg = new AppConfig();
            _config = defaultCfg;
            Save();
            return defaultCfg;
        }

        string json = File.ReadAllText(_configPath);
        return JsonSerializer.Deserialize<AppConfig>(json, JsonOpts) ?? new AppConfig();
    }
}
