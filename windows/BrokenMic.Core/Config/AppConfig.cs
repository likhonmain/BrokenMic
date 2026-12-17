using System.Text.Json;
using BrokenMic.Core.Protocol;

namespace BrokenMic.Core.Config;

public sealed class AppConfig
{
    private static readonly object SaveLock = new();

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
    public bool StartMenuShortcutInitialized { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = false;
    public double HudLeft { get; set; } = double.NaN;
    public double HudTop { get; set; } = double.NaN;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool DisablePersistence { get; set; } = false;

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
                    if (float.IsNaN(cfg.InputGain) || float.IsInfinity(cfg.InputGain) || cfg.InputGain < 0.2f || cfg.InputGain > 4.0f)
                    {
                        cfg.InputGain = float.IsNaN(cfg.InputGain) || float.IsInfinity(cfg.InputGain)
                            ? 1.0f
                            : Math.Clamp(cfg.InputGain, 0.2f, 4.0f);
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
        if (DisablePersistence) return;
        lock (SaveLock)
        {
            try
            {
                var dir = Path.GetDirectoryName(ConfigPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                var tmpPath = ConfigPath + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, ConfigPath, overwrite: true);
            }
            catch { }
        }
    }
}
