using System.Text.Json.Serialization;

namespace BrokenMic.Core.Protocol;

public enum PacketType : byte
{
    Hello = 1,
    HelloAck = 2,
    AudioOpus = 3,
    AudioPcm = 4,
    CmdCapture = 5,
    Status = 6,
    Ping = 7,
    Pong = 8,
    Goodbye = 9
}

[Flags]
public enum PacketFlags : ushort
{
    None = 0,
    Fec = 0x0001,
    Muted = 0x0002,
    Yielded = 0x0004,
    Remote = 0x0008,
    PcWantCapture = 0x0010,
    RoleActive = 0x0020
}

public enum TransportKind
{
    None = 0,
    Usb = 1,
    Lan = 2,
    Tailscale = 3,
    Bluetooth = 4
}

public enum CodecKind
{
    Opus = 0,
    Pcm16 = 1
}

public enum CaptureMode
{
    AutoOnDemand = 0,
    AlwaysActive = 1
}

public enum MicIndicatorState
{
    MasterOff = 0,
    Disconnected = 1,
    Standby = 2,
    Live = 3,
    PausedYielded = 4,
    Muted = 5,
    Error = 6
}

public sealed class HelloPayload
{
    [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = "";
    [JsonPropertyName("deviceName")] public string DeviceName { get; set; } = "Android Phone";
    [JsonPropertyName("transport")] public string Transport { get; set; } = "LAN";
    [JsonPropertyName("codec")] public string Codec { get; set; } = "OPUS";
    [JsonPropertyName("sampleRate")] public int SampleRate { get; set; } = 48000;
    [JsonPropertyName("channels")] public int Channels { get; set; } = 1;
    [JsonPropertyName("frameMs")] public int FrameMs { get; set; } = 20;
    [JsonPropertyName("appVersion")] public string AppVersion { get; set; } = "1.0";
    [JsonPropertyName("remoteMode")] public bool RemoteMode { get; set; }
}

public sealed class HelloAckPayload
{
    [JsonPropertyName("accepted")] public bool Accepted { get; set; } = true;
    [JsonPropertyName("role")] public string Role { get; set; } = "ACTIVE";
    [JsonPropertyName("captureActive")] public bool CaptureActive { get; set; }
    [JsonPropertyName("pcName")] public string PcName { get; set; } = Environment.MachineName;
    [JsonPropertyName("pcId")] public string PcId { get; set; } = "";
    [JsonPropertyName("lanIp")] public string LanIp { get; set; } = "";
    [JsonPropertyName("tailscaleIp")] public string TailscaleIp { get; set; } = "";
    [JsonPropertyName("udpPort")] public int UdpPort { get; set; } = ProtocolConstants.DefaultUdpPort;
    [JsonPropertyName("tcpPort")] public int TcpPort { get; set; } = ProtocolConstants.DefaultTcpPort;
    [JsonPropertyName("btMac")] public string BtMac { get; set; } = "";
}

public sealed class CmdCapturePayload
{
    [JsonPropertyName("capture")] public bool Capture { get; set; }
    [JsonPropertyName("role")] public string Role { get; set; } = "ACTIVE";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

public sealed class PhoneStatusPayload
{
    [JsonPropertyName("state")] public string State { get; set; } = "IDLE";
    [JsonPropertyName("yieldedBy")] public string YieldedBy { get; set; } = "";
    [JsonPropertyName("batteryPct")] public int BatteryPct { get; set; } = -1;
    [JsonPropertyName("encodeUs")] public long EncodeUs { get; set; }
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
}

public sealed class DiscoveryReplyPayload
{
    [JsonPropertyName("pcId")] public string PcId { get; set; } = "";
    [JsonPropertyName("pcName")] public string PcName { get; set; } = Environment.MachineName;
    [JsonPropertyName("lanIp")] public string LanIp { get; set; } = "";
    [JsonPropertyName("tailscaleIp")] public string TailscaleIp { get; set; } = "";
    [JsonPropertyName("udpPort")] public int UdpPort { get; set; } = ProtocolConstants.DefaultUdpPort;
    [JsonPropertyName("tcpPort")] public int TcpPort { get; set; } = ProtocolConstants.DefaultTcpPort;
    [JsonPropertyName("btMac")] public string BtMac { get; set; } = "";
    [JsonPropertyName("micNeeded")] public bool MicNeeded { get; set; }
    [JsonPropertyName("masterEnabled")] public bool MasterEnabled { get; set; }
}

public sealed class GoodbyePayload
{
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

public sealed class ConnectedPhoneInfo
{
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public TransportKind Transport { get; set; }
    public CodecKind Codec { get; set; }
    public bool IsActive { get; set; }
    public bool IsPrimary { get; set; }
    public bool IsYielded { get; set; }
    public string YieldedBy { get; set; } = "";
    public bool IsPhoneMuted { get; set; }
    public int BatteryPct { get; set; } = -1;
    public double RttMs { get; set; }
    public double JitterMs { get; set; }
    public double PacketLossPct { get; set; }
    public long EncodeUs { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public string EndpointLabel { get; set; } = "";
}

public sealed class LiveTelemetrySnapshot
{
    public MicIndicatorState IndicatorState { get; init; }
    public bool MasterEnabled { get; init; }
    public bool PcMuted { get; init; }
    public bool PcMicRequested { get; init; }
    public string ActiveWindowsApp { get; init; } = "";
    public string ActivePhoneName { get; init; } = "";
    public string ActivePhoneId { get; init; } = "";
    public TransportKind ActiveTransport { get; init; }
    public CodecKind ActiveCodec { get; init; }
    public double RttMs { get; init; }
    public double JitterMs { get; init; }
    public double PacketLossPct { get; init; }
    public double DecodeMs { get; init; }
    public long PhoneEncodeUs { get; init; }
    public float RmsLevel { get; init; }
    public float PeakLevel { get; init; }
    public float DbFs { get; init; }
    public float[] SpectrumBars { get; init; } = new float[12];
    public string StatusText { get; init; } = "";
    public string ErrorText { get; init; } = "";
    public bool AudioStalled { get; init; }
    public bool BleAdvertising { get; init; }
    public bool BtServerRunning { get; init; }
    public int JitterBufferDepthFrames { get; init; }
    public long PacketsReceived { get; init; }
    public long PacketsLost { get; init; }
    public List<ConnectedPhoneInfo> ConnectedPhones { get; init; } = new();
}

public static class ProtocolConstants
{
    public const byte Magic0 = 0x42; // 'B'
    public const byte Magic1 = 0x4D; // 'M'
    public const byte Version = 1;
    public const int HeaderSize = 16;
    public const int MaxPayloadSize = 65536;
    public const int DefaultDiscoveryPort = 48719;
    public const int DefaultUdpPort = 48720;
    public const int DefaultTcpPort = 48721;
    public const int DefaultWakePort = 48722;
    public const int SampleRate = 48000;
    public const int Channels = 1;
    public const int FrameMs = 20;
    public const int FrameSamples = SampleRate * FrameMs / 1000; // 960
    public const ushort BleCompanyId = 0xFFFF;
    public const string DiscoveryMagic = "BMIC_DISCOVER_V1";
    public const string WakeMagic = "BMIC_WAKE";
    public static readonly Guid RfcommServiceUuid = new("7b424d49-4300-4e45-5400-42524f4b454e");

    public static TransportKind ParseTransport(string? s) => (s ?? "").ToUpperInvariant() switch
    {
        "USB" => TransportKind.Usb,
        "LAN" or "WIFI" => TransportKind.Lan,
        "TAILSCALE" or "TS" => TransportKind.Tailscale,
        "BT" or "BLUETOOTH" => TransportKind.Bluetooth,
        _ => TransportKind.Lan
    };

    public static string TransportShortName(TransportKind k) => k switch
    {
        TransportKind.Usb => "USB",
        TransportKind.Lan => "Wi-Fi",
        TransportKind.Tailscale => "Tailscale",
        TransportKind.Bluetooth => "BT",
        _ => "—"
    };

    public static int TransportPriority(TransportKind k) => k switch
    {
        TransportKind.Usb => 4,
        TransportKind.Lan => 3,
        TransportKind.Tailscale => 2,
        TransportKind.Bluetooth => 1,
        _ => 0
    };
}
