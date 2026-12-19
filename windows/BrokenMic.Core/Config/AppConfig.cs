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
    public bool DockNearTray { get; set; } = false;
    public bool CloseToTray { get; set; } = true;
    public double? WindowLeft { get; set; } = null;
    public double? WindowTop { get; set; } = null;
    public double? WindowWidth { get; set; } = null;
    public double? WindowHeight { get; set; } = null;
    public bool WindowMaximized { get; set; } = false;
    public bool StartWithWindows { get; set; } = true;
    public bool AutoStartInitialized { get; set; } = false;
    public bool StartMenuShortcutInitialized { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = false;
    public double HudLeft { get; set; } = double.NaN;
    public double HudTop { get; set; } = double.NaN;

    // Appearance Studio preferences (default: Adaptive OS Light/Dark + bundled Clean Sans)
    public string ThemeId { get; set; } = "system";
    public string FontId { get; set; } = "clean_sans";
    public string AccentHex { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool DisablePersistence { get; set; } = false;

    /// <summary>
    /// True when running from the self-contained Portable archive (marker file <c>portable.mode</c> next to the executable).
    /// Portable mode stores settings locally in <c>./Data</c> and skips automatic Registry/Start Menu modifications.
    /// </summary>
    public static bool IsPortableMode =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.mode"));

    public static string ConfigPath => IsPortableMode
        ? Path.Combine(AppContext.BaseDirectory, "Data", "config.json")
        : Path.Combine(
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
                    if (cfg.WindowLeft.HasValue && (double.IsNaN(cfg.WindowLeft.Value) || double.IsInfinity(cfg.WindowLeft.Value)))
                    {
                        cfg.WindowLeft = null;
                        changed = true;
                    }
                    if (cfg.WindowTop.HasValue && (double.IsNaN(cfg.WindowTop.Value) || double.IsInfinity(cfg.WindowTop.Value)))
                    {
                        cfg.WindowTop = null;
                        changed = true;
                    }
                    if (cfg.WindowWidth.HasValue && (double.IsNaN(cfg.WindowWidth.Value) || double.IsInfinity(cfg.WindowWidth.Value) || cfg.WindowWidth.Value < 400))
                    {
                        cfg.WindowWidth = null;
                        changed = true;
                    }
                    if (cfg.WindowHeight.HasValue && (double.IsNaN(cfg.WindowHeight.Value) || double.IsInfinity(cfg.WindowHeight.Value) || cfg.WindowHeight.Value < 360))
                    {
                        cfg.WindowHeight = null;
                        changed = true;
                    }
                    // Migrate pre-v1.4 configs once so StartWithWindows defaults ON automatically,
                    // while still respecting any manual opt-out afterward (and stay OFF by default in portable mode).
                    if (!cfg.AutoStartInitialized)
                    {
                        cfg.StartWithWindows = !IsPortableMode;
                        cfg.AutoStartInitialized = true;
                        changed = true;
                    }
                    if (string.IsNullOrWhiteSpace(cfg.ThemeId))
                    {
                        cfg.ThemeId = "system";
                        changed = true;
                    }
                    if (string.IsNullOrWhiteSpace(cfg.FontId))
                    {
                        cfg.FontId = "clean_sans";
                        changed = true;
                    }
                    if (cfg.AccentHex == null)
                    {
                        cfg.AccentHex = "";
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
            StartWithWindows = !IsPortableMode,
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
                if (WindowLeft.HasValue && (double.IsNaN(WindowLeft.Value) || double.IsInfinity(WindowLeft.Value))) WindowLeft = null;
                if (WindowTop.HasValue && (double.IsNaN(WindowTop.Value) || double.IsInfinity(WindowTop.Value))) WindowTop = null;
                if (WindowWidth.HasValue && (double.IsNaN(WindowWidth.Value) || double.IsInfinity(WindowWidth.Value))) WindowWidth = null;
                if (WindowHeight.HasValue && (double.IsNaN(WindowHeight.Value) || double.IsInfinity(WindowHeight.Value))) WindowHeight = null;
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
