using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using BrokenMic.Core.Audio;
using BrokenMic.Core.Config;
using BrokenMic.Core.Protocol;

namespace BrokenMic.Core.Transports;

/// <summary>
/// Central BrokenMic PC engine:
/// - Coordinates UDP (LAN + Tailscale), TCP (USB ADB), Bluetooth RFCOMM, and BLE Proximity Beacon
/// - Monitors Windows capture sessions (WasapiMicMonitor) for On-Demand mic activation
/// - Arbitrates multiple phones cleanly (First-Connected Wins + Preferred Primary + 1-Click Switch)
/// - Seamlessly promotes/switches transports for the same phone (USB > LAN > Tailscale > BT)
/// - Runs 20 ms precision audio decode/DSP/render pump with stall detection and real RTT metrics
/// </summary>
public sealed class TransportOrchestrator : IDisposable
{
    private sealed class PeerRecord
    {
        public string DeviceId { get; init; } = "";
        public string DeviceName { get; set; } = "Android Phone";
        public TransportKind Transport { get; set; }
        public CodecKind Codec { get; set; } = CodecKind.Opus;
        public System.Net.IPEndPoint? UdpEndPoint { get; set; }
        public StreamPeerSession? StreamSession { get; set; }
        public bool IsYielded { get; set; }
        public string YieldedBy { get; set; } = "";
        public bool IsPhoneMuted { get; set; }
        public int BatteryPct { get; set; } = -1;
        public long EncodeUs { get; set; }
        public double RttMs { get; set; }
        public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastAudioPacketUtc { get; set; } = DateTime.MinValue;
        public bool LastSentCaptureState { get; set; }
        public string LastSentRole { get; set; } = "";
        public string ReportedState { get; set; } = "IDLE";
        public DateTime LastCaptureCmdSentUtc { get; set; } = DateTime.MinValue;
        public DateTime ConnectedUtc { get; init; } = DateTime.UtcNow;
    }

    private readonly object _stateLock = new();
    private readonly ConcurrentDictionary<string, PeerRecord> _peers = new();
    private readonly ConcurrentDictionary<string, System.Net.IPEndPoint> _lastKnownUdpEndpoints = new();
    private readonly UdpAudioServer _udp = new();
    private readonly TcpAudioServer _tcp = new();
    private readonly BluetoothRfcommServer _bt = new();
    private readonly BleBeaconPublisher _ble = new();

    private CancellationTokenSource? _cts;
    private Task? _audioPumpTask;
    private Task? _maintenanceTask;
    private string? _activeDeviceId;
    private string? _manualActiveDeviceId;
    private bool _pcMicRequested;
    private string _activeWindowsApp = "";
    private bool _masterEnabled;
    private bool _pcMuted;
    private DateTime _captureRequestedSinceUtc = DateTime.MinValue;
    private DateTime _lastWakePokeUtc = DateTime.MinValue;
    private DateTime _lastIdleWakePokeUtc = DateTime.MinValue;
    private bool _stallReported;
    private string _lastError = "";
    private int _txSeq;

    public AppConfig Config { get; }
    public AudioPipeline Pipeline { get; } = new();
    public WasapiAudioOutput AudioOutput { get; } = new();
    public WasapiMicMonitor MicMonitor { get; } = new();

    public string CurrentLanIp { get; private set; } = "";
    public string CurrentTailscaleIp { get; private set; } = "";
    public string CurrentBtMac { get; private set; } = "";

    public bool MasterEnabled => _masterEnabled;
    public bool PcMuted => _pcMuted;
    public bool BleAdvertising => _ble.IsAdvertising;
    public string BleStatus => _ble.StatusMessage;
    public bool BtServerRunning => _bt.IsRunning;
    public string BtStatus => _bt.StatusMessage;

    public event Action<LiveTelemetrySnapshot>? TelemetryUpdated;
    public event Action<string, string>? AlertRaised; // (title, message)

    public TransportOrchestrator(AppConfig config)
    {
        Config = config;
        _masterEnabled = config.MasterEnabled;
        ApplyDspConfig();

        _udp.PacketReceived += OnUdpPacket;
        _udp.BuildDiscoveryReply = BuildDiscoveryReply;
        _tcp.PacketReceived += OnStreamPacket;
        _tcp.PeerDisconnected += OnStreamDisconnected;
        _bt.PacketReceived += OnStreamPacket;
        _bt.PeerDisconnected += OnStreamDisconnected;
        MicMonitor.MicUsageChanged += OnWindowsMicUsageChanged;
    }

    public async Task StartAsync(bool headless = false)
    {
        Stop();
        RefreshNetworkInfo();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _tcp.EnableAutoAdbReverse = Config.EnableUsbAdbBridge;
        _udp.Start(Config.UdpPort, Config.EnableLanDiscovery ? ProtocolConstants.DefaultDiscoveryPort : 0);
        _tcp.Start(Config.TcpPort);

        if (Config.EnableBluetoothRfcomm)
            await _bt.StartAsync().ConfigureAwait(false);

        if (!headless)
        {
            // Always auto-resolve the virtual mic loopback pair so stale v1.0.x saved IDs
            // (e.g. CABLE In 16ch or AudioRelay Virtual Speakers) can never break input routing.
            AudioOutput.Start(null);
            MicMonitor.GracePeriodMs = Config.OnDemandGraceMs;
            MicMonitor.Start(null);
        }

        UpdateBleBeacon();

        _audioPumpTask = Task.Run(() => AudioPumpLoop(ct), ct);
        _maintenanceTask = Task.Run(() => MaintenanceLoop(ct), ct);
        if (_masterEnabled && _peers.IsEmpty)
        {
            _lastIdleWakePokeUtc = DateTime.UtcNow;
            _ = WakeKnownPhonesAsync(ct);
        }
        EmitTelemetry();
    }

    public void Stop()
    {
        BroadcastGoodbye("PC_SHUTDOWN");
        try { _cts?.Cancel(); } catch { }
        try { _audioPumpTask?.Wait(500); } catch { }
        try { _maintenanceTask?.Wait(500); } catch { }

        _ble.Stop();
        _bt.Stop();
        _tcp.Stop();
        _udp.Stop();
        MicMonitor.Stop();
        AudioOutput.Stop();

        _peers.Clear();
        lock (_stateLock)
        {
            _activeDeviceId = null;
            _manualActiveDeviceId = null;
            _stallReported = false;
            _lastError = "";
        }
        _cts?.Dispose();
        _cts = null;
    }

    public void SetMasterEnabled(bool enabled)
    {
        lock (_stateLock)
        {
            if (_masterEnabled == enabled) return;
            _masterEnabled = enabled;
            Config.MasterEnabled = enabled;
            Config.Save();
        }

        if (!enabled)
        {
            BroadcastGoodbye("PC_MASTER_OFF");
            _ble.Stop();
            Pipeline.Reset();
            _peers.Clear();
            lock (_stateLock)
            {
                _activeDeviceId = null;
                _manualActiveDeviceId = null;
                _stallReported = false;
                _lastError = "";
            }
        }
        else
        {
            RefreshNetworkInfo();
            UpdateBleBeacon();
            if (_peers.IsEmpty)
            {
                _lastIdleWakePokeUtc = DateTime.UtcNow;
                _ = WakeKnownPhonesAsync(_cts?.Token ?? CancellationToken.None);
            }
        }
        EmitTelemetry();
    }

    public void SetPcMuted(bool muted)
    {
        _pcMuted = muted;
        Pipeline.Muted = muted;
        EmitTelemetry();
    }

    public void SetCaptureMode(CaptureMode mode)
    {
        Config.CaptureMode = mode;
        Config.Save();
        SyncCaptureCommandsToPeers(force: true);
        UpdateBleBeacon();
        EmitTelemetry();
    }

    public void ApplyDspConfig()
    {
        Pipeline.Dsp.EnableHighPass = Config.EnableHighPassFilter;
        Pipeline.Dsp.EnableNoiseSuppression = Config.EnableNoiseSuppression;
        Pipeline.Dsp.EnableNoiseGate = Config.EnableNoiseGate;
        Pipeline.Dsp.NoiseGateThresholdDb = Config.NoiseGateThresholdDb;
        Pipeline.Dsp.Gain = Config.InputGain;
    }

    public void SwitchAudioDevices(string renderId, string captureId)
    {
        Config.PreferredRenderDeviceId = renderId;
        Config.PreferredCaptureDeviceId = captureId;
        Config.Save();
        AudioOutput.Start(renderId);
        MicMonitor.Start(captureId);
        EmitTelemetry();
    }

    /// <summary>Re-binds internal VB-CABLE feeder and virtual mic monitor automatically (zero output UI).</summary>
    public void ReinitializeVirtualMic()
    {
        Config.PreferredRenderDeviceId = "";
        Config.PreferredCaptureDeviceId = "";
        Config.Save();
        AudioOutput.Start(null);
        MicMonitor.Start(null);
        EmitTelemetry();
    }

    /// <summary>1-Click switch to a specific connected phone (when multiple phones are online).</summary>
    public void SwitchActivePhone(string deviceId)
    {
        SwitchActivePhoneInternal(deviceId, markManualOverride: true);
    }

    private void SwitchActivePhoneInternal(string deviceId, bool markManualOverride)
    {
        if (!_peers.TryGetValue(deviceId, out var targetPeer)) return;

        bool changed;
        bool shouldWake = false;
        string? wakeIp = null;
        lock (_stateLock)
        {
            if (markManualOverride)
                _manualActiveDeviceId = deviceId;

            changed = !string.Equals(_activeDeviceId, deviceId, StringComparison.Ordinal);
            if (changed)
            {
                _activeDeviceId = deviceId;
                Pipeline.SetTransportHint(targetPeer.Transport);
                _captureRequestedSinceUtc = ShouldCaptureBeActive() ? DateTime.UtcNow : DateTime.MinValue;
                _stallReported = false;
                _lastError = "";
                targetPeer.LastAudioPacketUtc = DateTime.MinValue;

                if (ShouldCaptureBeActive() &&
                    targetPeer.UdpEndPoint != null &&
                    (DateTime.UtcNow - targetPeer.LastSeenUtc).TotalSeconds > 1.5)
                {
                    shouldWake = true;
                    wakeIp = targetPeer.UdpEndPoint.Address.ToString();
                }
            }
        }

        if (changed)
        {
            Pipeline.Reset();
            SyncCaptureCommandsToPeers(force: true);
            if (shouldWake && !string.IsNullOrWhiteSpace(wakeIp))
            {
                _ = SendWakePokeToIpAsync(wakeIp, _cts?.Token ?? CancellationToken.None);
            }

            if (ShouldCaptureBeActive() && targetPeer.StreamSession == null && targetPeer.UdpEndPoint != null)
            {
                var switchStamp = DateTime.UtcNow;
                var ct = _cts?.Token ?? CancellationToken.None;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(120, ct).ConfigureAwait(false);
                        if (_masterEnabled && ShouldCaptureBeActive() &&
                            string.Equals(_activeDeviceId, deviceId, StringComparison.Ordinal) &&
                            _peers.TryGetValue(deviceId, out var p) &&
                            p.LastAudioPacketUtc < switchStamp)
                        {
                            SyncCaptureCommandsToPeers(force: true);
                        }
                    }
                    catch { }
                }, ct);
            }
        }

        EmitTelemetry();
    }

    public void SetPrimaryPhone(string deviceId)
    {
        if (!_peers.TryGetValue(deviceId, out var p)) return;

        lock (_stateLock)
        {
            Config.PrimaryPhoneDeviceId = p.DeviceId;
            Config.PrimaryPhoneName = p.DeviceName;
            _manualActiveDeviceId = null;
        }
        Config.Save();
        SwitchActivePhoneInternal(deviceId, markManualOverride: false);
    }

    public void HandlePcSuspend()
    {
        BroadcastGoodbye("PC_SLEEP");
        _ble.Stop();
        Pipeline.Reset();
    }

    public void HandlePcResume()
    {
        RefreshNetworkInfo();
        if (_masterEnabled)
        {
            UpdateBleBeacon();
            if (_peers.IsEmpty)
            {
                _lastIdleWakePokeUtc = DateTime.UtcNow;
                _ = WakeKnownPhonesAsync(_cts?.Token ?? CancellationToken.None);
            }
        }
    }

    public void RefreshNetworkInfo()
    {
        CurrentLanIp = NetworkInfoHelper.GetPrimaryLanIpv4();
        CurrentTailscaleIp = NetworkInfoHelper.GetTailscaleIpv4();
        CurrentBtMac = NetworkInfoHelper.GetLocalBluetoothMac();
    }

    public string BuildPairingPayloadJson()
    {
        RefreshNetworkInfo();
        var info = new DiscoveryReplyPayload
        {
            PcId = Config.PcId,
            PcName = Environment.MachineName,
            LanIp = CurrentLanIp,
            TailscaleIp = CurrentTailscaleIp,
            UdpPort = Config.UdpPort,
            TcpPort = Config.TcpPort,
            BtMac = CurrentBtMac,
            MicNeeded = ShouldCaptureBeActive(),
            MasterEnabled = _masterEnabled
        };
        return System.Text.Json.JsonSerializer.Serialize(info);
    }

    private DiscoveryReplyPayload BuildDiscoveryReply() => new()
    {
        PcId = Config.PcId,
        PcName = Environment.MachineName,
        LanIp = CurrentLanIp,
        TailscaleIp = CurrentTailscaleIp,
        UdpPort = Config.UdpPort,
        TcpPort = Config.TcpPort,
        BtMac = CurrentBtMac,
        MicNeeded = ShouldCaptureBeActive(),
        MasterEnabled = _masterEnabled
    };

    private bool ShouldCaptureBeActive()
    {
        if (!_masterEnabled) return false;
        return Config.CaptureMode == CaptureMode.AlwaysActive || _pcMicRequested;
    }

    private void OnWindowsMicUsageChanged(bool active, string appName)
    {
        bool shouldPokeWake = false;
        lock (_stateLock)
        {
            _pcMicRequested = active;
            _activeWindowsApp = active ? appName : "";
            _captureRequestedSinceUtc = active ? DateTime.UtcNow : DateTime.MinValue;
            if (!active) _stallReported = false;
            if (active)
            {
                if (_peers.IsEmpty)
                {
                    shouldPokeWake = true;
                }
                else if (_activeDeviceId != null && _peers.TryGetValue(_activeDeviceId, out var ap) &&
                         (DateTime.UtcNow - ap.LastSeenUtc).TotalSeconds > 2.0)
                {
                    shouldPokeWake = true;
                }
            }
        }
        SyncCaptureCommandsToPeers(force: false);
        if (shouldPokeWake && _masterEnabled)
        {
            _lastWakePokeUtc = DateTime.UtcNow;
            _ = WakeKnownPhonesAsync(_cts?.Token ?? CancellationToken.None);
        }
        UpdateBleBeacon();
        EmitTelemetry();
    }

    private void OnUdpPacket(BmicPacket pkt, System.Net.IPEndPoint ep, TransportKind transport)
    {
        if (!_masterEnabled) return;
        HandleIncomingPacket(pkt, transport, ep, null);
    }

    private void OnStreamPacket(BmicPacket pkt, StreamPeerSession session)
    {
        if (!_masterEnabled) return;
        HandleIncomingPacket(pkt, session.Transport, null, session);
    }

    private void OnStreamDisconnected(StreamPeerSession session)
    {
        var match = _peers.Values.FirstOrDefault(p => p.StreamSession?.SessionKey == session.SessionKey);
        if (match != null)
        {
            RemovePeer(match.DeviceId);
        }
    }

    private void HandleIncomingPacket(BmicPacket pkt, TransportKind transport, System.Net.IPEndPoint? udpEp, StreamPeerSession? streamSession)
    {
        switch (pkt.Type)
        {
            case PacketType.Hello:
                HandleHello(pkt, transport, udpEp, streamSession);
                break;

            case PacketType.AudioOpus:
            case PacketType.AudioPcm:
            {
                var peer = FindPeerByEndpoint(udpEp, streamSession);
                if (peer == null)
                {
                    SendRehelloRequired(udpEp, streamSession);
                    return;
                }
                peer.LastSeenUtc = DateTime.UtcNow;
                peer.LastAudioPacketUtc = DateTime.UtcNow;
                if (peer.DeviceId == _activeDeviceId)
                {
                    _stallReported = false;
                    _lastError = "";
                    Pipeline.EnqueueAudioPacket(pkt);
                }
                break;
            }

            case PacketType.Status:
            {
                var peer = FindPeerByEndpoint(udpEp, streamSession);
                if (peer == null)
                {
                    SendRehelloRequired(udpEp, streamSession);
                    return;
                }
                var st = pkt.DeserializeJson<PhoneStatusPayload>();
                if (st == null) return;
                peer.LastSeenUtc = DateTime.UtcNow;
                peer.BatteryPct = st.BatteryPct;
                peer.EncodeUs = st.EncodeUs;
                peer.ReportedState = st.State.ToUpperInvariant();
                bool wasYielded = peer.IsYielded;
                peer.IsYielded = st.State.Equals("YIELDED", StringComparison.OrdinalIgnoreCase);
                peer.YieldedBy = peer.IsYielded ? st.YieldedBy : "";
                peer.IsPhoneMuted = st.State.Equals("MUTED", StringComparison.OrdinalIgnoreCase);
                if (peer.IsYielded && !wasYielded && peer.DeviceId == _activeDeviceId && ShouldCaptureBeActive())
                {
                    Pipeline.Meter.DecayToSilence();
                }
                if (st.State.Equals("ERROR", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(st.Detail))
                {
                    _lastError = st.Detail;
                    AlertRaised?.Invoke("BrokenMic Phone Error", st.Detail);
                }
                // Self-heal immediately if phone reports IDLE while PC actively wants audio
                if (peer.DeviceId == _activeDeviceId && ShouldCaptureBeActive() &&
                    !peer.IsYielded && !peer.IsPhoneMuted && peer.ReportedState == "IDLE")
                {
                    SyncCaptureCommandsToPeers(force: true);
                }
                EmitTelemetry();
                break;
            }

            case PacketType.Ping:
            {
                var peer = FindPeerByEndpoint(udpEp, streamSession);
                if (peer == null)
                {
                    // CRITICAL: Never send PONG to an unregistered/expired phone!
                    // Replying PONG traps the phone in a zombie Standby state where the phone thinks
                    // it's connected while Windows has dropped it from _peers.
                    SendRehelloRequired(udpEp, streamSession);
                    break;
                }
                peer.LastSeenUtc = DateTime.UtcNow;
                var pong = BmicPacket.CreatePong(pkt.Payload, NextSeq());
                _ = SendRawAsync(pong, udpEp, streamSession);
                break;
            }

            case PacketType.Pong:
            {
                var peer = FindPeerByEndpoint(udpEp, streamSession);
                if (peer != null && pkt.Payload.Length >= 8)
                {
                    long sentUs = BinaryPrimitives.ReadInt64LittleEndian(pkt.Payload);
                    long nowUs = Stopwatch.GetTimestamp() * 1_000_000L / Stopwatch.Frequency;
                    double rttMs = (nowUs - sentUs) / 1000.0;
                    if (rttMs >= 0 && rttMs < 5000)
                    {
                        peer.RttMs = peer.RttMs == 0 ? rttMs : peer.RttMs * 0.7 + rttMs * 0.3;
                    }
                    peer.LastSeenUtc = DateTime.UtcNow;
                }
                break;
            }

            case PacketType.Goodbye:
            {
                var peer = FindPeerByEndpoint(udpEp, streamSession);
                if (peer != null) RemovePeer(peer.DeviceId);
                break;
            }
        }
    }

    private void HandleHello(BmicPacket pkt, TransportKind actualTransport, System.Net.IPEndPoint? udpEp, StreamPeerSession? streamSession)
    {
        var hello = pkt.DeserializeJson<HelloPayload>();
        if (hello == null || string.IsNullOrWhiteSpace(hello.DeviceId)) return;

        var reported = ProtocolConstants.ParseTransport(hello.Transport);
        var effectiveTransport = actualTransport == TransportKind.Usb ? TransportKind.Usb
            : actualTransport == TransportKind.Bluetooth ? TransportKind.Bluetooth
            : actualTransport == TransportKind.Tailscale ? TransportKind.Tailscale
            : reported;

        var peer = _peers.GetOrAdd(hello.DeviceId, id => new PeerRecord { DeviceId = id });
        bool upgraded = false;

        lock (_stateLock)
        {
            // Check staleness BEFORE updating LastSeenUtc!
            bool wasStale = (DateTime.UtcNow - peer.LastSeenUtc).TotalSeconds > 2.5;
            bool endpointChanged = (udpEp != null && !udpEp.Equals(peer.UdpEndPoint))
                                || (streamSession != null && streamSession != peer.StreamSession);

            peer.DeviceName = string.IsNullOrWhiteSpace(hello.DeviceName) ? "Android Phone" : hello.DeviceName;
            peer.Codec = hello.Codec.Equals("PCM16", StringComparison.OrdinalIgnoreCase) ? CodecKind.Pcm16 : CodecKind.Opus;
            peer.LastSeenUtc = DateTime.UtcNow;

            // Accept higher/equal priority transport, stale transport replacement, OR explicit client transport switch
            // (e.g. phone switched from Wi-Fi LAN -> Mobile Data Tailscale or Bluetooth RFCOMM).
            int oldPrio = ProtocolConstants.TransportPriority(peer.Transport);
            int newPrio = ProtocolConstants.TransportPriority(effectiveTransport);
            if (peer.Transport == TransportKind.None || newPrio >= oldPrio || wasStale || endpointChanged)
            {
                if (peer.StreamSession != null && peer.StreamSession != streamSession)
                {
                    try { peer.StreamSession.Dispose(); } catch { }
                }
                peer.Transport = effectiveTransport;
                peer.UdpEndPoint = udpEp;
                peer.StreamSession = streamSession;
                peer.RttMs = 0; // reset RTT for the newly selected transport
                upgraded = true;
            }
            if (udpEp != null)
            {
                _lastKnownUdpEndpoints[peer.DeviceId] = udpEp;
                RememberPhoneIp(udpEp.Address);
            }

            // Multi-Phone Arbitration: First-Connected Wins + Preferred Primary Phone
            // Respect explicit manual selection so a background HELLO from the saved primary
            // phone never steals active status away from a phone the user intentionally picked.
            if (_activeDeviceId == null || !_peers.ContainsKey(_activeDeviceId))
            {
                _activeDeviceId = peer.DeviceId;
                _manualActiveDeviceId = null;
                Pipeline.SetTransportHint(peer.Transport);
            }
            else if (_activeDeviceId != peer.DeviceId &&
                     _manualActiveDeviceId == null &&
                     !string.IsNullOrWhiteSpace(Config.PrimaryPhoneDeviceId) &&
                     peer.DeviceId == Config.PrimaryPhoneDeviceId &&
                     !ShouldCaptureBeActive())
            {
                // Silently promote preferred primary phone while idle
                _activeDeviceId = peer.DeviceId;
                Pipeline.SetTransportHint(peer.Transport);
            }
            else if (_activeDeviceId == peer.DeviceId && upgraded)
            {
                Pipeline.SetTransportHint(peer.Transport);
            }
        }

        bool isActive = peer.DeviceId == _activeDeviceId;
        bool wantCapture = isActive && ShouldCaptureBeActive();
        peer.LastSentRole = isActive ? "ACTIVE" : "STANDBY";
        peer.LastSentCaptureState = wantCapture;

        var ack = BmicPacket.CreateJson(PacketType.HelloAck, new HelloAckPayload
        {
            Accepted = true,
            Role = peer.LastSentRole,
            CaptureActive = wantCapture,
            PcName = Environment.MachineName,
            PcId = Config.PcId,
            LanIp = CurrentLanIp,
            TailscaleIp = CurrentTailscaleIp,
            UdpPort = Config.UdpPort,
            TcpPort = Config.TcpPort,
            BtMac = CurrentBtMac
        }, NextSeq());

        _ = SendToPeerAsync(peer, ack);
        SyncCaptureCommandsToPeers(force: false);
        EmitTelemetry();
    }

    private PeerRecord? FindPeerByEndpoint(System.Net.IPEndPoint? udpEp, StreamPeerSession? streamSession)
    {
        if (streamSession != null)
            return _peers.Values.FirstOrDefault(p => p.StreamSession?.SessionKey == streamSession.SessionKey);
        if (udpEp != null)
            return _peers.Values.FirstOrDefault(p => p.UdpEndPoint != null && p.UdpEndPoint.Equals(udpEp));
        return null;
    }

    private void RemovePeer(string deviceId)
    {
        if (!_peers.TryRemove(deviceId, out var removed)) return;
        bool wasActive = false;
        lock (_stateLock)
        {
            if (string.Equals(_manualActiveDeviceId, deviceId, StringComparison.Ordinal))
                _manualActiveDeviceId = null;

            if (_activeDeviceId == deviceId)
            {
                wasActive = true;
                // Promote preferred primary if connected, otherwise earliest connected remaining peer
                var next = _peers.Values.FirstOrDefault(p => p.DeviceId == Config.PrimaryPhoneDeviceId)
                        ?? _peers.Values.OrderBy(p => p.ConnectedUtc).ThenBy(p => p.DeviceId, StringComparer.Ordinal).FirstOrDefault();
                _activeDeviceId = next?.DeviceId;
                if (next != null)
                {
                    Pipeline.SetTransportHint(next.Transport);
                    next.LastAudioPacketUtc = DateTime.MinValue;
                }
                _captureRequestedSinceUtc = ShouldCaptureBeActive() ? DateTime.UtcNow : DateTime.MinValue;
                _stallReported = false;
                _lastError = "";
            }
        }

        if (wasActive)
        {
            Pipeline.Reset();
            SyncCaptureCommandsToPeers(force: true);
        }
        EmitTelemetry();
    }

    private void SyncCaptureCommandsToPeers(bool force)
    {
        bool captureWanted = ShouldCaptureBeActive();
        string reason = Config.CaptureMode == CaptureMode.AlwaysActive
            ? "Always Active"
            : _activeWindowsApp;

        string? activeId;
        lock (_stateLock) { activeId = _activeDeviceId; }

        // Notify newly demoted STANDBY peers first, then ACTIVE peer so switching is crisp & conflict-free
        var ordered = _peers.Values
            .OrderBy(p => string.Equals(p.DeviceId, activeId, StringComparison.Ordinal) ? 1 : 0)
            .ToList();

        DateTime now = DateTime.UtcNow;
        foreach (var peer in ordered)
        {
            bool isActive = string.Equals(peer.DeviceId, activeId, StringComparison.Ordinal);
            bool shouldStream = isActive && captureWanted;
            string role = isActive ? "ACTIVE" : "STANDBY";

            if (force || peer.LastSentCaptureState != shouldStream || peer.LastSentRole != role)
            {
                peer.LastSentCaptureState = shouldStream;
                peer.LastSentRole = role;
                peer.LastCaptureCmdSentUtc = now;
                var cmd = BmicPacket.CreateJson(PacketType.CmdCapture, new CmdCapturePayload
                {
                    Capture = shouldStream,
                    Role = role,
                    Reason = reason
                }, NextSeq());
                _ = SendToPeerAsync(peer, cmd);
            }
        }
    }

    private void BroadcastGoodbye(string reason)
    {
        var pkt = BmicPacket.CreateJson(PacketType.Goodbye, new GoodbyePayload { Reason = reason }, NextSeq());
        foreach (var peer in _peers.Values)
            _ = SendToPeerAsync(peer, pkt);
    }

    private void SendRehelloRequired(System.Net.IPEndPoint? udpEp, StreamPeerSession? streamSession)
    {
        var pkt = BmicPacket.CreateJson(PacketType.Goodbye, new GoodbyePayload { Reason = "REHELLO_REQUIRED" }, NextSeq());
        _ = SendRawAsync(pkt, udpEp, streamSession);
    }

    private void RememberPhoneIp(IPAddress addr)
    {
        if (addr.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(addr)) return;
        string ipStr = addr.ToString();
        if (string.IsNullOrWhiteSpace(ipStr)) return;
        var list = Config.LastKnownPhoneIps ??= new List<string>();
        if (list.Count > 0 && list[0].Equals(ipStr, StringComparison.Ordinal)) return;
        list.RemoveAll(x => string.Equals(x, ipStr, StringComparison.Ordinal));
        list.Insert(0, ipStr);
        while (list.Count > 4) list.RemoveAt(list.Count - 1);
        Config.Save();
    }

    private static bool IsTailscaleIpv4(IPAddress addr)
    {
        if (addr.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = addr.GetAddressBytes();
        return b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    private async Task WakeKnownPhonesAsync(CancellationToken ct)
    {
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ep in _lastKnownUdpEndpoints.Values)
        {
            if (ep.Address.AddressFamily == AddressFamily.InterNetwork)
                targets.Add(ep.Address.ToString());
        }
        lock (_stateLock)
        {
            if (Config.LastKnownPhoneIps != null)
            {
                foreach (var ip in Config.LastKnownPhoneIps)
                {
                    if (!string.IsNullOrWhiteSpace(ip))
                        targets.Add(ip.Trim());
                }
            }
        }
        if (targets.Count == 0) return;

        var tasks = targets.Select(ip => SendWakePokeToIpAsync(ip, ct)).ToArray();
        try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
    }

    private async Task SendWakePokeToIpAsync(string ipStr, CancellationToken ct)
    {
        if (Config.WakePort <= 0 || !IPAddress.TryParse(ipStr, out var addr)) return;
        string advertisePcIp = IPAddress.IsLoopback(addr)
            ? "127.0.0.1"
            : (IsTailscaleIpv4(addr) && !string.IsNullOrWhiteSpace(CurrentTailscaleIp)
                ? CurrentTailscaleIp
                : CurrentLanIp);
        string msg = $"{ProtocolConstants.WakeMagic}:{advertisePcIp}:{Config.UdpPort}\n";
        byte[] payload = Encoding.UTF8.GetBytes(msg);

        // 1. Unicast UDP wake datagram to fixed phone wake port (48722)
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            await udp.SendAsync(payload, payload.Length, new IPEndPoint(addr, Config.WakePort)).ConfigureAwait(false);
        }
        catch { }

        // 2. TCP hardware WoWLAN wake packet (IPV4_TCP_Packet wakes Android Wi-Fi firmware out of Deep Suspend!)
        try
        {
            using var tcp = new TcpClient(AddressFamily.InterNetwork);
            tcp.NoDelay = true;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(650);
            await tcp.ConnectAsync(addr, Config.WakePort, timeoutCts.Token).ConfigureAwait(false);
            var stream = tcp.GetStream();
            await stream.WriteAsync(payload, timeoutCts.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch { }
    }

    private Task SendToPeerAsync(PeerRecord peer, BmicPacket pkt)
        => SendRawAsync(pkt, peer.UdpEndPoint, peer.StreamSession);

    private Task SendRawAsync(BmicPacket pkt, System.Net.IPEndPoint? udpEp, StreamPeerSession? streamSession)
    {
        if (streamSession != null) return streamSession.SendAsync(pkt);
        if (udpEp != null) return _udp.SendAsync(pkt, udpEp);
        return Task.CompletedTask;
    }

    private void UpdateBleBeacon()
    {
        if (!Config.EnableBleBeacon || !_masterEnabled)
        {
            _ble.Stop();
            return;
        }
        _ble.StartOrUpdate(
            Config.PcId,
            CurrentLanIp,
            (ushort)Config.UdpPort,
            pcEnabled: _masterEnabled,
            micNeeded: ShouldCaptureBeActive(),
            hasTailscale: !string.IsNullOrWhiteSpace(CurrentTailscaleIp));
    }

    private async Task AudioPumpLoop(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ProtocolConstants.FrameMs));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false)) break;

                if (_masterEnabled && ShouldCaptureBeActive() && _activeDeviceId != null)
                {
                    var frame = Pipeline.PullNextFrame();
                    if (frame != null)
                    {
                        AudioOutput.WriteMono48kFrame(frame);
                    }
                    else
                    {
                        Pipeline.Meter.DecayToSilence();
                        AudioOutput.WriteSilenceFrame();
                    }
                }
                else
                {
                    Pipeline.Meter.DecayToSilence();
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private async Task MaintenanceLoop(CancellationToken ct)
    {
        int tick = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(150, ct).ConfigureAwait(false);
                tick++;

                DateTime now = DateTime.UtcNow;

                // Every ~1s: ping all connected peers (embedding desired capture/role flags for self-healing!)
                // Generous 35s peer expiry absorbs Android screen-off Wi-Fi DTIM power-save naps cleanly.
                if (tick % 7 == 0)
                {
                    long nowUs = Stopwatch.GetTimestamp() * 1_000_000L / Stopwatch.Frequency;
                    bool wantCap = ShouldCaptureBeActive();
                    foreach (var peer in _peers.Values.ToList())
                    {
                        if ((now - peer.LastSeenUtc).TotalSeconds > 35.0)
                        {
                            RemovePeer(peer.DeviceId);
                        }
                        else
                        {
                            bool isActive = peer.DeviceId == _activeDeviceId;
                            var pingFlags = PacketFlags.None;
                            if (isActive) pingFlags |= PacketFlags.RoleActive;
                            if (isActive && wantCap) pingFlags |= PacketFlags.PcWantCapture;
                            var ping = BmicPacket.CreatePing(nowUs, NextSeq(), pingFlags);
                            _ = SendToPeerAsync(peer, ping);
                        }
                    }
                }

                // Every ~15s: refresh LAN/Tailscale IP and update BLE beacon if IP changed
                if (tick % 100 == 0)
                {
                    RefreshNetworkInfo();
                    if (_masterEnabled) UpdateBleBeacon();
                }

                // Continuous self-healing retry & sleeping-phone hardware Wake-on-Packet:
                if (_masterEnabled && ShouldCaptureBeActive())
                {
                    if (_peers.IsEmpty && (now - _lastWakePokeUtc).TotalSeconds > 2.0)
                    {
                        _lastWakePokeUtc = now;
                        foreach (var ep in _lastKnownUdpEndpoints.Values)
                            SendRehelloRequired(ep, null);
                        _ = WakeKnownPhonesAsync(ct);
                    }

                    if (_activeDeviceId != null && _peers.TryGetValue(_activeDeviceId, out var activePeer))
                    {
                        bool expectingAudio = !activePeer.IsYielded && !activePeer.IsPhoneMuted && !_pcMuted;
                        double sinceReq = _captureRequestedSinceUtc == DateTime.MinValue ? 999 : (now - _captureRequestedSinceUtc).TotalSeconds;
                        double sinceAudio = activePeer.LastAudioPacketUtc == DateTime.MinValue
                            ? sinceReq
                            : (now - activePeer.LastAudioPacketUtc).TotalSeconds;
                        double sinceLastCmd = (now - activePeer.LastCaptureCmdSentUtc).TotalSeconds;

                        if (expectingAudio && sinceAudio > 1.0 && sinceLastCmd > 1.2)
                        {
                            activePeer.LastCaptureCmdSentUtc = now;
                            SyncCaptureCommandsToPeers(force: true);
                            if (activePeer.UdpEndPoint != null)
                            {
                                _ = SendWakePokeToIpAsync(activePeer.UdpEndPoint.Address.ToString(), ct);
                            }
                        }

                        if (expectingAudio && sinceReq > 2.5 && sinceAudio > 2.5 && !_stallReported)
                        {
                            _stallReported = true;
                            _lastError = $"No audio arriving from {activePeer.DeviceName} — retrying...";
                            AlertRaised?.Invoke("BrokenMic Audio Stalled", _lastError);
                        }
                    }
                }
                else if (_masterEnabled && _peers.IsEmpty && (now - _lastIdleWakePokeUtc).TotalSeconds > 12.0)
                {
                    _lastIdleWakePokeUtc = now;
                    _ = WakeKnownPhonesAsync(ct);
                }

                EmitTelemetry();
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    public LiveTelemetrySnapshot GetSnapshot()
    {
        PeerRecord? activePeer = null;
        string? activeId;
        bool micReq;
        string winApp;

        lock (_stateLock)
        {
            activeId = _activeDeviceId;
            micReq = _pcMicRequested;
            winApp = _activeWindowsApp;
        }

        if (activeId != null) _peers.TryGetValue(activeId, out activePeer);

        var (rms, peak, dbFs, bars, lastAudioUtc) = Pipeline.Meter.Snapshot();
        var (jitterMs, decodeMs, lossPct, rxCount, lostCount, bufDepth) = Pipeline.GetStats();
        bool wantCapture = ShouldCaptureBeActive();
        bool audioFresh = (DateTime.UtcNow - lastAudioUtc).TotalMilliseconds < 1500;
        bool stalled = wantCapture && activePeer != null && !activePeer.IsYielded && !activePeer.IsPhoneMuted && !_pcMuted && _stallReported;

        MicIndicatorState state;
        string statusText;
        string errorText = "";

        if (!_masterEnabled)
        {
            state = MicIndicatorState.MasterOff;
            statusText = "BrokenMic OFF";
        }
        else if (activePeer == null)
        {
            if (micReq)
            {
                state = MicIndicatorState.Error;
                statusText = $"No phone connected ({winApp} wants mic)";
                errorText = "No phone microphone connected!";
            }
            else
            {
                state = MicIndicatorState.Disconnected;
                statusText = "Waiting for phone...";
            }
        }
        else if (_pcMuted || activePeer.IsPhoneMuted)
        {
            state = MicIndicatorState.Muted;
            statusText = _pcMuted ? "Muted on PC" : $"Muted on {activePeer.DeviceName}";
        }
        else if (activePeer.IsYielded)
        {
            state = MicIndicatorState.PausedYielded;
            string by = string.IsNullOrWhiteSpace(activePeer.YieldedBy) ? "Phone app" : activePeer.YieldedBy;
            statusText = $"Paused — {by} using phone mic";
        }
        else if (stalled)
        {
            state = MicIndicatorState.Error;
            statusText = $"Audio stalled from {activePeer.DeviceName}";
            errorText = _lastError;
        }
        else if (wantCapture)
        {
            state = MicIndicatorState.Live;
            string tName = ProtocolConstants.TransportShortName(activePeer.Transport);
            string target = string.IsNullOrWhiteSpace(winApp) ? "Always Active" : winApp;
            statusText = audioFresh
                ? $"LIVE • {activePeer.DeviceName} ({tName} • {activePeer.RttMs:F0}ms) → {target}"
                : $"Starting mic on {activePeer.DeviceName}...";
        }
        else
        {
            state = MicIndicatorState.Standby;
            string tName = ProtocolConstants.TransportShortName(activePeer.Transport);
            statusText = $"Standby • {activePeer.DeviceName} ({tName}) — Phone mic free";
        }

        var phoneList = _peers.Values
            .OrderBy(p => p.ConnectedUtc)
            .ThenBy(p => p.DeviceId, StringComparer.Ordinal)
            .Select(p => new ConnectedPhoneInfo
        {
            DeviceId = p.DeviceId,
            DeviceName = p.DeviceName,
            Transport = p.Transport,
            Codec = p.Codec,
            IsActive = p.DeviceId == activeId,
            IsPrimary = p.DeviceId == Config.PrimaryPhoneDeviceId,
            IsYielded = p.IsYielded,
            YieldedBy = p.YieldedBy,
            IsPhoneMuted = p.IsPhoneMuted,
            BatteryPct = p.BatteryPct,
            RttMs = p.RttMs,
            JitterMs = p.DeviceId == activeId ? jitterMs : 0,
            PacketLossPct = p.DeviceId == activeId ? lossPct : 0,
            EncodeUs = p.EncodeUs,
            LastSeenUtc = p.LastSeenUtc,
            EndpointLabel = p.StreamSession?.EndpointLabel ?? p.UdpEndPoint?.ToString() ?? ""
        }).ToList();

        return new LiveTelemetrySnapshot
        {
            IndicatorState = state,
            MasterEnabled = _masterEnabled,
            PcMuted = _pcMuted,
            PcMicRequested = wantCapture,
            ActiveWindowsApp = winApp,
            ActivePhoneName = activePeer?.DeviceName ?? "",
            ActivePhoneId = activePeer?.DeviceId ?? "",
            ActiveTransport = activePeer?.Transport ?? TransportKind.None,
            ActiveCodec = activePeer?.Codec ?? CodecKind.Opus,
            RttMs = activePeer?.RttMs ?? 0,
            JitterMs = jitterMs,
            PacketLossPct = lossPct,
            DecodeMs = decodeMs,
            PhoneEncodeUs = activePeer?.EncodeUs ?? 0,
            RmsLevel = rms,
            PeakLevel = peak,
            DbFs = dbFs,
            SpectrumBars = bars,
            StatusText = statusText,
            ErrorText = errorText,
            AudioStalled = stalled,
            BleAdvertising = _ble.IsAdvertising,
            BtServerRunning = _bt.IsRunning,
            JitterBufferDepthFrames = bufDepth,
            PacketsReceived = rxCount,
            PacketsLost = lostCount,
            ConnectedPhones = phoneList
        };
    }

    private void EmitTelemetry() => TelemetryUpdated?.Invoke(GetSnapshot());
    private ushort NextSeq() => unchecked((ushort)Interlocked.Increment(ref _txSeq));

    public void Dispose()
    {
        Stop();
        Pipeline.Dispose();
        AudioOutput.Dispose();
        MicMonitor.Dispose();
        _ble.Dispose();
        _bt.Dispose();
        _tcp.Dispose();
        _udp.Dispose();
    }
}
