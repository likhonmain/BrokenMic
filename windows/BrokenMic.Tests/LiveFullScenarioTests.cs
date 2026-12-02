using System.Diagnostics;
using BrokenMic.Core.Audio;
using BrokenMic.Core.Config;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Xunit;
using Xunit.Abstractions;

namespace BrokenMic.Tests;

/// <summary>
/// Full hardware-in-the-loop scenario verification against the live OnePlus 15 over Wi-Fi + ADB.
/// Guarded by BROKENMIC_LIVE_SCENARIOS=1.
/// </summary>
[Collection("LiveHardware")]
public class LiveFullScenarioTests
{
    private readonly ITestOutputHelper _out;
    public LiveFullScenarioTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public async Task FullLiveLifecycle_ZeroTouchDiscovery_OnDemandTrigger_PreEmptiveYield_AndUsbUpgrade()
    {
        if (Environment.GetEnvironmentVariable("BROKENMIC_LIVE_SCENARIOS") != "1")
        {
            _out.WriteLine("Skipped (set BROKENMIC_LIVE_SCENARIOS=1 to run full live device scenarios).");
            return;
        }

        string adbTarget = Environment.GetEnvironmentVariable("BROKENMIC_ADB_TARGET") ?? "";
        Assert.False(string.IsNullOrWhiteSpace(adbTarget), "Set BROKENMIC_ADB_TARGET (e.g. 192.168.x.x:5555 or USB serial) to run live scenarios.");
        var captures = VirtualCableHelper.ListEndpoints(DataFlow.Capture);
        Assert.NotEmpty(captures);

        var cfg = new AppConfig
        {
            MasterEnabled = true,
            CaptureMode = CaptureMode.AutoOnDemand,
            OnDemandGraceMs = 400,
            UdpPort = ProtocolConstants.DefaultUdpPort,
            TcpPort = ProtocolConstants.DefaultTcpPort,
            EnableBleBeacon = true,
            EnableBluetoothRfcomm = true,
            EnableUsbAdbBridge = false,
            EnableNoiseSuppression = true,
            EnableHighPassFilter = true
        };

        using var orch = new TransportOrchestrator(cfg);
        orch.MicMonitor.IncludeSelfProcessForTesting = true;
        await orch.StartAsync(headless: false);
        _out.WriteLine($"[STEP 1] PC AutoOnDemand Server UP on LAN={orch.CurrentLanIp}:{cfg.UdpPort}");

        // 1. Wait for ZERO-TOUCH auto-discovery (prefs had NO pc_lan_ip!)
        var discSw = Stopwatch.StartNew();
        LiveTelemetrySnapshot snap = orch.GetSnapshot();
        while (discSw.Elapsed.TotalSeconds < 12 && string.IsNullOrWhiteSpace(snap.ActivePhoneName))
        {
            await Task.Delay(200);
            snap = orch.GetSnapshot();
        }
        Assert.False(string.IsNullOrWhiteSpace(snap.ActivePhoneName), "Zero-touch LAN auto-discovery failed!");
        _out.WriteLine($"[PASS 1] Zero-Touch LAN Discovery connected '{snap.ActivePhoneName}' via {snap.ActiveTransport} in {discSw.Elapsed.TotalMilliseconds:F0} ms");

        // 2. Verify STANDBY invariant: phone mic is CLOSED while no Windows app is recording!
        await Task.Delay(1200);
        snap = orch.GetSnapshot();
        Assert.Equal(MicIndicatorState.Standby, snap.IndicatorState);
        Assert.Equal(0, snap.PacketsReceived);
        _out.WriteLine($"[PASS 2] Standby verified: state={snap.IndicatorState}, packetsReceived={snap.PacketsReceived} (phone mic completely OFF)");

        // 3. Open REAL Windows capture session -> verify WASAPI On-Demand wakes OnePlus 15 mic and audio arrives!
        using var en = new MMDeviceEnumerator();
        using var capDev = en.GetDevice(captures[0].Id);
        using var winCap = new WasapiCapture(capDev);

        var wakeSw = Stopwatch.StartNew();
        winCap.StartRecording();

        while (wakeSw.Elapsed.TotalSeconds < 6)
        {
            await Task.Delay(40);
            snap = orch.GetSnapshot();
            if (snap.PacketsReceived >= 1) break;
        }
        double wakeToFirstPacketMs = wakeSw.Elapsed.TotalMilliseconds;
        Assert.True(snap.PacketsReceived >= 1, "Phone did not start streaming after Windows app opened mic!");
        _out.WriteLine($"[PASS 3] On-Demand Trigger -> First live Opus frame arrived in {wakeToFirstPacketMs:F1} ms (active Windows app='{snap.ActiveWindowsApp}')");

        // Let it stream for 3 seconds to gather live metrics
        await Task.Delay(3000);
        snap = orch.GetSnapshot();
        long rxBeforeYield = snap.PacketsReceived;
        Assert.Equal(MicIndicatorState.Live, snap.IndicatorState);
        Assert.True(rxBeforeYield >= 80, $"Expected >=80 frames during 3s live capture, got {rxBeforeYield}");
        _out.WriteLine($"[LIVE LAN METRICS] RTT={snap.RttMs:F2}ms, Jitter={snap.JitterMs:F2}ms, PhoneEnc={snap.PhoneEncodeUs / 1000.0:F2}ms, PcDec={snap.DecodeMs:F2}ms, rx={snap.PacketsReceived}, lost={snap.PacketsLost}");

        // 4. Test Pre-Emptive Yield IPC (exact same protocol BrokenMicHook sends from system_server to 127.0.0.1:48799!)
        var yieldSw = Stopwatch.StartNew();
        string yieldAck = RunAdbSu(adbTarget, "python3 -c '' 2>/dev/null || (exec 3<>/dev/tcp/127.0.0.1/48799 2>/dev/null && printf 'YIELD:com.facebook.orca\\n' >&3 && read -t 1 line <&3 && echo $line) || toybox nc 127.0.0.1 48799 <<< 'YIELD:com.facebook.orca'");
        // Wait for PC to receive STATUS(YIELDED)
        while (yieldSw.Elapsed.TotalSeconds < 4)
        {
            await Task.Delay(50);
            snap = orch.GetSnapshot();
            if (snap.IndicatorState == MicIndicatorState.PausedYielded) break;
        }
        double yieldPropagateMs = yieldSw.Elapsed.TotalMilliseconds;
        _out.WriteLine($"[YIELD IPC] ack='{yieldAck.Trim()}', pcState={snap.IndicatorState}, status='{snap.StatusText}', elapsed={yieldPropagateMs:F1}ms");
        Assert.Equal(MicIndicatorState.PausedYielded, snap.IndicatorState);

        // Verify audio actually stopped arriving during yield
        long rxAtYield = orch.GetSnapshot().PacketsReceived;
        await Task.Delay(800);
        long rxDuringYield = orch.GetSnapshot().PacketsReceived;
        Assert.True(rxDuringYield - rxAtYield <= 3, $"Phone kept streaming during yield! delta={rxDuringYield - rxAtYield}");
        _out.WriteLine($"[PASS 4] Pre-Emptive Yield verified: PC paused cleanly ('{snap.StatusText}'), frames during yield delta={rxDuringYield - rxAtYield}");

        // 5. Send RESUME -> verify phone automatically resumes streaming to Windows!
        var resumeSw = Stopwatch.StartNew();
        RunAdbSu(adbTarget, "toybox nc 127.0.0.1 48799 <<< 'RESUME:com.facebook.orca'");
        while (resumeSw.Elapsed.TotalSeconds < 5)
        {
            await Task.Delay(80);
            snap = orch.GetSnapshot();
            if (snap.IndicatorState == MicIndicatorState.Live && snap.PacketsReceived > rxDuringYield + 10) break;
        }
        Assert.Equal(MicIndicatorState.Live, snap.IndicatorState);
        Assert.True(snap.PacketsReceived > rxDuringYield + 10, "Phone did not auto-resume after RESUME!");
        _out.WriteLine($"[PASS 5] Auto-Resume after competing app finished: resumed in {resumeSw.Elapsed.TotalMilliseconds:F0} ms (rx={snap.PacketsReceived})");

        // 6. Close Windows capture session -> verify On-Demand returns phone cleanly to STANDBY!
        winCap.StopRecording();
        var stopSw = Stopwatch.StartNew();
        while (stopSw.Elapsed.TotalSeconds < 5)
        {
            await Task.Delay(80);
            snap = orch.GetSnapshot();
            if (snap.IndicatorState == MicIndicatorState.Standby) break;
        }
        Assert.Equal(MicIndicatorState.Standby, snap.IndicatorState);
        long rxAfterStop = snap.PacketsReceived;
        await Task.Delay(800);
        Assert.True(orch.GetSnapshot().PacketsReceived - rxAfterStop <= 2, "Phone kept streaming after Windows stopped capturing!");
        _out.WriteLine($"[PASS 6] On-Demand Stop verified: returned to Standby in {stopSw.Elapsed.TotalMilliseconds:F0} ms, phone mic closed!");

        // 7. Live Seamless Transport Promotion (LAN -> USB TCP via adb reverse!)
        RunAdb($"-s {adbTarget} reverse tcp:{cfg.TcpPort} tcp:{cfg.TcpPort}");
        var promoSw = Stopwatch.StartNew();
        while (promoSw.Elapsed.TotalSeconds < 10)
        {
            await Task.Delay(200);
            snap = orch.GetSnapshot();
            if (snap.ActiveTransport == TransportKind.Usb) break;
        }
        Assert.Equal(TransportKind.Usb, snap.ActiveTransport);
        await Task.Delay(1500); // let Ping/Pong settle on USB TCP
        snap = orch.GetSnapshot();
        _out.WriteLine($"[PASS 7] Seamless Live Promotion LAN -> USB TCP in {promoSw.Elapsed.TotalMilliseconds:F0} ms! Measured ADB-TCP RTT={snap.RttMs:F2} ms");

        // Clean up adb reverse so Wi-Fi stays default
        RunAdb($"-s {adbTarget} reverse --remove tcp:{cfg.TcpPort}");
    }

    private static string RunAdb(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "adb",
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p != null && p.WaitForExit(4000))
                return p.StandardOutput.ReadToEnd();
        }
        catch { }
        return "";
    }

    private static string RunAdbSu(string target, string cmd)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "adb",
                Arguments = $"-s {target} shell su",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return "";
            p.StandardInput.WriteLine(cmd);
            p.StandardInput.Close();
            p.WaitForExit(4000);
            return p.StandardOutput.ReadToEnd();
        }
        catch { return ""; }
    }
}
