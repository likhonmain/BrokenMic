using System.Text.Json;
using BrokenMic.Core.Protocol;

namespace BrokenMic.Core.Config;

public sealed class AppConfig
{
    public string PcId { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public bool MasterEnabled { get; set; } = true;
    public CaptureMode CaptureMode { get; set; } = CaptureMode.AutoOnDemand;
    public string PreferredRenderDeviceId { get; set; } = "";
    public string PreferredCaptureDeviceId { get; set; } = "";
    public string PrimaryPhoneDeviceId { get; set; } = "";
    public string PrimaryPhoneName { get; set; } = "";
    public float InputGain { get; set; } = 1.0f;
    public bool EnableNoiseSuppression { get; set; } = false;
    public bool EnableHighPassFilter { get; set; } = false;
    public bool EnableNoiseGate { get; set; } = false;
    public float NoiseGateThresholdDb { get; set; } = -48f;
    public int OnDemandGraceMs { get; set; } = 1500;
    public int UdpPort { get; set; } = ProtocolConstants.DefaultUdpPort;
    public int TcpPort { get; set; } = ProtocolConstants.DefaultTcpPort;
    public int WakePort { get; set; } = ProtocolConstants.DefaultWakePort;
    public List<string> LastKnownPhoneIps { get; set; } = new();
    public bool EnableBleBeacon { get; set; } = true;
    public bool EnableBluetoothRfcomm { get; set; } = true;
    public bool EnableUsbAdbBridge { get; set; } = true;
    public bool EnableLanDiscovery { get; set; } = true;
    public bool EnableFloatingHud { get; set; } = true;
    public bool DockNearTray { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool AutoStartInitialized { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = false;
    public double HudLeft { get; set; } = double.NaN;
    public double HudTop { get; set; } = double.NaN;

    public static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "BrokenMic",
        "config.json");

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json);
                if (cfg != null)
                {
                    bool changed = false;
                    if (string.IsNullOrWhiteSpace(cfg.PcId))
                    {
                        cfg.PcId = Guid.NewGuid().ToString("N")[..12];
                        changed = true;
                    }
                    // Migrate pre-v1.4 configs once so StartWithWindows defaults ON automatically,
                    // while still respecting any manual opt-out afterward.
                    if (!cfg.AutoStartInitialized)
                    {
                        cfg.StartWithWindows = true;
                        cfg.AutoStartInitialized = true;
                        changed = true;
                    }
                    if (changed) cfg.Save();
                    return cfg;
                }
            }
        }
        catch { }

        var fresh = new AppConfig
        {
            StartWithWindows = true,
            AutoStartInitialized = true
        };
        fresh.Save();
        return fresh;
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
        }
        catch { }
    }
}
