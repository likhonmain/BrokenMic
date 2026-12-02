using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace BrokenMic.Core.Audio;

public sealed class AudioEndpointItem
{
    public string Id { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public bool IsDefault { get; init; }
    public bool IsVirtualCable { get; init; }
    public override string ToString() => IsDefault ? $"{FriendlyName} (Default)" : FriendlyName;
}

public sealed class LoopbackTestResult
{
    public bool Passed { get; init; }
    public float PeakLevel { get; init; }
    public double MeasuredLatencyMs { get; init; }
    public string Message { get; init; } = "";
}

public static class VirtualCableHelper
{
    public const string VbCableOfficialZipUrl = "https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack45.zip";

    public static List<AudioEndpointItem> ListEndpoints(DataFlow flow)
    {
        var list = new List<AudioEndpointItem>();
        try
        {
            using var en = new MMDeviceEnumerator();
            string defaultId = "";
            try { defaultId = en.GetDefaultAudioEndpoint(flow, Role.Console).ID; } catch { }

            foreach (var dev in en.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (dev)
                {
                    string name = dev.FriendlyName;
                    bool isVirtual = name.Contains("CABLE", StringComparison.OrdinalIgnoreCase)
                                  || name.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase)
                                  || name.Contains("Virtual", StringComparison.OrdinalIgnoreCase);
                    list.Add(new AudioEndpointItem
                    {
                        Id = dev.ID,
                        FriendlyName = name,
                        IsDefault = dev.ID == defaultId,
                        IsVirtualCable = isVirtual
                    });
                }
            }
        }
        catch { }
        return list;
    }

    public static bool IsVbCableInstalled()
    {
        var renders = ListEndpoints(DataFlow.Render);
        var captures = ListEndpoints(DataFlow.Capture);
        return renders.Any(r => r.FriendlyName.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase))
            && captures.Any(c => c.FriendlyName.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase));
    }

    public static MMDevice? FindBestRenderDevice(MMDeviceEnumerator en)
    {
        var all = en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).ToList();
        MMDevice? pick =
            all.FirstOrDefault(d => d.FriendlyName.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(d => d.FriendlyName.Contains("VoiceMeeter Input", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(d => d.FriendlyName.Contains("Virtual Speakers", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault();

        foreach (var d in all)
            if (d != pick) d.Dispose();
        return pick;
    }

    public static MMDevice? FindBestCaptureDevice(MMDeviceEnumerator en)
    {
        var all = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
        MMDevice? pick =
            all.FirstOrDefault(d => d.FriendlyName.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(d => d.FriendlyName.Contains("VoiceMeeter Out", StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(d => d.FriendlyName.Contains("Virtual Mic", StringComparison.OrdinalIgnoreCase));

        foreach (var d in all)
            if (d != pick) d.Dispose();
        return pick;
    }

    /// <summary>
    /// Verifies that audio played to renderDeviceId actually loops back into captureDeviceId
    /// (e.g. VB-CABLE CABLE Input -> CABLE Output) and measures the real loopback delay in ms.
    /// </summary>
    public static LoopbackTestResult TestLoopbackPair(string renderDeviceId, string captureDeviceId)
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            using var renderDev = en.GetDevice(renderDeviceId);
            using var capDev = en.GetDevice(captureDeviceId);

            using var capture = new WasapiCapture(capDev, useEventSync: true, audioBufferMillisecondsLength: 10);
            var sw = new Stopwatch();
            float maxPeak = 0;
            double firstDetectMs = -1;
            long toneStartTick = 0;

            capture.DataAvailable += (_, e) =>
            {
                if (e.BytesRecorded <= 0) return;
                int samples = e.BytesRecorded / 4;
                for (int i = 0; i < samples; i++)
                {
                    float v = MathF.Abs(BitConverter.ToSingle(e.Buffer, i * 4));
                    if (v > maxPeak) maxPeak = v;
                    if (firstDetectMs < 0 && toneStartTick > 0 && v > 0.05f)
                    {
                        firstDetectMs = (Stopwatch.GetTimestamp() - toneStartTick) * 1000.0 / Stopwatch.Frequency;
                    }
                }
            };

            var mix = renderDev.AudioClient.MixFormat;
            var provider = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels))
            {
                ReadFully = true
            };

            using var output = new WasapiOut(renderDev, AudioClientShareMode.Shared, useEventSync: true, latency: 15);
            output.Init(provider);

            capture.StartRecording();
            output.Play();
            Thread.Sleep(60);

            // Generate 250ms 440Hz sine burst
            int frames = mix.SampleRate / 4;
            byte[] toneBytes = new byte[frames * mix.Channels * 4];
            int idx = 0;
            double inc = 2.0 * Math.PI * 440.0 / mix.SampleRate;
            for (int f = 0; f < frames; f++)
            {
                float s = (float)(0.45 * Math.Sin(f * inc));
                int bits = BitConverter.SingleToInt32Bits(s);
                for (int c = 0; c < mix.Channels; c++)
                {
                    toneBytes[idx++] = (byte)(bits & 0xFF);
                    toneBytes[idx++] = (byte)((bits >> 8) & 0xFF);
                    toneBytes[idx++] = (byte)((bits >> 16) & 0xFF);
                    toneBytes[idx++] = (byte)((bits >> 24) & 0xFF);
                }
            }

            toneStartTick = Stopwatch.GetTimestamp();
            provider.AddSamples(toneBytes, 0, toneBytes.Length);
            Thread.Sleep(350);

            output.Stop();
            capture.StopRecording();

            if (maxPeak > 0.05f)
            {
                return new LoopbackTestResult
                {
                    Passed = true,
                    PeakLevel = maxPeak,
                    MeasuredLatencyMs = Math.Max(0, firstDetectMs),
                    Message = $"Loopback verified! Peak {maxPeak:F2}, measured driver latency {firstDetectMs:F1} ms."
                };
            }

            return new LoopbackTestResult
            {
                Passed = false,
                PeakLevel = maxPeak,
                Message = $"No signal looped from '{renderDev.FriendlyName}' to '{capDev.FriendlyName}'. Install VB-CABLE (CABLE Input -> CABLE Output) for true virtual microphone loopback."
            };
        }
        catch (Exception ex)
        {
            return new LoopbackTestResult { Passed = false, Message = $"Loopback test error: {ex.Message}" };
        }
    }

    /// <summary>Downloads official VB-CABLE driver zip and launches its x64 installer with UAC elevation.</summary>
    public static async Task<(bool Launched, string Message)> DownloadAndLaunchVbCableInstallerAsync()
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "BrokenMic_VBCable");
            Directory.CreateDirectory(dir);
            string zipPath = Path.Combine(dir, "VBCABLE_Driver_Pack45.zip");
            string extractDir = Path.Combine(dir, "extracted");

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            byte[] data = await http.GetByteArrayAsync(VbCableOfficialZipUrl).ConfigureAwait(false);
            await File.WriteAllBytesAsync(zipPath, data).ConfigureAwait(false);

            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
            ZipFile.ExtractToDirectory(zipPath, extractDir);

            string setupExe = Path.Combine(extractDir, "VBCABLE_Setup_x64.exe");
            if (!File.Exists(setupExe))
                setupExe = Directory.GetFiles(extractDir, "*Setup_x64*.exe", SearchOption.AllDirectories).FirstOrDefault() ?? "";

            if (string.IsNullOrEmpty(setupExe))
                return (false, "Could not locate VBCABLE_Setup_x64.exe inside downloaded archive.");

            Process.Start(new ProcessStartInfo
            {
                FileName = setupExe,
                UseShellExecute = true,
                Verb = "runas"
            });

            return (true, "Launched VB-CABLE installer. Click 'Install Driver', then click Refresh Devices in BrokenMic.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to launch VB-CABLE installer: {ex.Message}");
        }
    }
}
