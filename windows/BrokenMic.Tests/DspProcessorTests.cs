using System.Diagnostics;
using BrokenMic.Core.Audio;
using BrokenMic.Core.Protocol;
using Xunit;
using Xunit.Abstractions;

namespace BrokenMic.Tests;

public class DspProcessorTests
{
    private readonly ITestOutputHelper _out;
    public DspProcessorTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void HighPassFilter_Attenuates30HzRumble_Passes1kHzVoice()
    {
        using var dsp = new DspProcessor(48000)
        {
            EnableHighPass = true,
            EnableNoiseSuppression = false,
            EnableNoiseGate = false,
            Gain = 1.0f
        };

        float lowRms = MeasureToneAfterDsp(dsp, 30.0, 0.5f);
        dsp.Reset();
        float voiceRms = MeasureToneAfterDsp(dsp, 1000.0, 0.5f);

        _out.WriteLine($"HPF 30Hz RMS={lowRms:F4}, 1000Hz RMS={voiceRms:F4}");
        Assert.True(lowRms < voiceRms * 0.25f, $"Expected 30Hz rumble to be strongly attenuated (low={lowRms}, voice={voiceRms})");
        Assert.True(voiceRms > 0.30f, $"Expected 1kHz voice to pass cleanly (voice={voiceRms})");
    }

    [Fact]
    public void SpectralNoiseSuppressor_ReducesStationaryNoiseAndIsFast()
    {
        using var dsp = new DspProcessor(48000)
        {
            EnableHighPass = false,
            EnableNoiseSuppression = true,
            EnableNoiseGate = false,
            Gain = 1.0f
        };

        var rng = new Random(12345);
        float[] frame = new float[ProtocolConstants.FrameSamples];

        // Feed 40 frames (800ms) of stationary fan-like background noise so estimator converges
        double rawNoiseSum = 0;
        double cleanNoiseSum = 0;
        long totalTicks = 0;

        for (int f = 0; f < 45; f++)
        {
            for (int i = 0; i < frame.Length; i++)
                frame[i] = (float)((rng.NextDouble() * 2.0 - 1.0) * 0.08);

            if (f >= 25)
                foreach (var v in frame) rawNoiseSum += v * v;

            long t0 = Stopwatch.GetTimestamp();
            dsp.ProcessInPlace(frame);
            totalTicks += Stopwatch.GetTimestamp() - t0;

            if (f >= 25)
                foreach (var v in frame) cleanNoiseSum += v * v;
        }

        double rawRms = Math.Sqrt(rawNoiseSum / (20 * frame.Length));
        double cleanRms = Math.Sqrt(cleanNoiseSum / (20 * frame.Length));
        double reductionDb = 20.0 * Math.Log10((rawRms + 1e-9) / (cleanRms + 1e-9));
        double avgMsPerFrame = (totalTicks * 1000.0 / Stopwatch.Frequency) / 45.0;

        _out.WriteLine($"Spectral Wiener: rawRMS={rawRms:F4}, denoisedRMS={cleanRms:F4}, reduction={reductionDb:F1} dB, avgCPU={avgMsPerFrame:F3} ms / 20ms frame");
        Assert.True(reductionDb > 6.0, $"Expected >6 dB noise floor reduction, got {reductionDb:F1} dB");
        Assert.True(avgMsPerFrame < 5.0, $"DSP too slow for real-time 20ms frames: {avgMsPerFrame:F3} ms");
    }

    [Fact]
    public void SoftLimiter_PreventsDigitalClippingUnderHighGain()
    {
        using var dsp = new DspProcessor(48000)
        {
            EnableHighPass = false,
            EnableNoiseSuppression = false,
            EnableNoiseGate = false,
            Gain = 4.0f
        };

        float[] frame = new float[ProtocolConstants.FrameSamples];
        for (int i = 0; i < frame.Length; i++)
            frame[i] = (float)(0.8 * Math.Sin(2 * Math.PI * 440.0 * i / 48000.0));

        dsp.ProcessInPlace(frame);

        float maxAbs = frame.Max(MathF.Abs);
        Assert.True(maxAbs <= 1.0f, $"Limiter allowed clipping: {maxAbs}");
        Assert.True(maxAbs > 0.85f, $"Expected strong signal near soft knee, got {maxAbs}");
        Assert.DoesNotContain(frame, f => float.IsNaN(f) || float.IsInfinity(f));
    }

    private static float MeasureToneAfterDsp(DspProcessor dsp, double freqHz, float amp)
    {
        float[] frame = new float[ProtocolConstants.FrameSamples];
        double phase = 0;
        double inc = 2.0 * Math.PI * freqHz / 48000.0;
        double sumSq = 0;
        int measured = 0;

        for (int f = 0; f < 15; f++)
        {
            for (int i = 0; i < frame.Length; i++)
            {
                frame[i] = (float)(amp * Math.Sin(phase));
                phase += inc;
            }
            dsp.ProcessInPlace(frame);
            if (f >= 5)
            {
                foreach (var s in frame) { sumSq += s * s; measured++; }
            }
        }
        return (float)Math.Sqrt(sumSq / measured);
    }
}
