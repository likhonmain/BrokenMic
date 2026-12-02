using System.Numerics;
using System.Runtime.InteropServices;

namespace BrokenMic.Core.Audio;

/// <summary>
/// Studio voice DSP chain:
/// 1. 80 Hz 2nd-order Butterworth High-Pass Filter (kills fan rumble / desk thumps)
/// 2. Spectral Wiener Noise Suppressor (512-pt Hann OLA FFT, minimum-statistics noise floor tracking)
///    OR native rnnoise.dll if present next to BrokenMic.exe
/// 3. Optional Smooth Noise Gate
/// 4. Input Gain + Soft-Knee Limiter (prevents hard digital clipping)
/// </summary>
public sealed class DspProcessor : IDisposable
{
    public bool EnableHighPass { get; set; } = true;
    public bool EnableNoiseSuppression { get; set; } = true;
    public bool EnableNoiseGate { get; set; } = false;
    public float NoiseGateThresholdDb { get; set; } = -48f;
    public float Gain { get; set; } = 1.0f;

    // 80 Hz 2nd-order Butterworth HPF @ 48 kHz
    private readonly float _b0, _b1, _b2, _a1, _a2;
    private float _hpZ1, _hpZ2;

    // 512-point overlap-add (hop = 256 = 5.33ms @ 48kHz) spectral Wiener denoiser
    private const int FftSize = 512;
    private const int HopSize = 256;
    private const int NumBins = FftSize / 2 + 1;
    private readonly float[] _window = new float[FftSize];
    private readonly float[] _inRing = new float[FftSize];
    private readonly float[] _outOla = new float[FftSize];
    private readonly float[] _noisePsd = new float[NumBins];
    private readonly float[] _prevGain = new float[NumBins];
    private readonly Complex[] _fftBuf = new Complex[FftSize];
    private int _inFill;
    private int _framesSeen;
    private bool _noiseInitialized;

    // Smooth noise gate envelope
    private float _gateEnv = 1f;

    // Optional native rnnoise.dll support (only active if user drops rnnoise.dll beside exe)
    private IntPtr _rnnoiseState = IntPtr.Zero;
    private readonly float[] _rnInBuf = new float[480];
    private readonly float[] _rnOutBuf = new float[480];
    private int _rnFill;
    public bool UsingNativeRnnoise => _rnnoiseState != IntPtr.Zero;

    public DspProcessor(int sampleRate = 48000)
    {
        // Butterworth 2nd-order HPF design at fc = 80 Hz
        double fc = 80.0;
        double k = Math.Tan(Math.PI * fc / sampleRate);
        double norm = 1.0 / (1.0 + Math.Sqrt(2.0) * k + k * k);
        _b0 = (float)(1.0 * norm);
        _b1 = (float)(-2.0 * norm);
        _b2 = (float)(1.0 * norm);
        _a1 = (float)(2.0 * (k * k - 1.0) * norm);
        _a2 = (float)((1.0 - Math.Sqrt(2.0) * k + k * k) * norm);

        // sqrt-Hann window for perfect COLA reconstruction at 50% overlap
        for (int i = 0; i < FftSize; i++)
            _window[i] = MathF.Sqrt(0.5f * (1f - MathF.Cos(2f * MathF.PI * i / FftSize)));

        Array.Fill(_prevGain, 1.0f);
        TryInitNativeRnnoise();
    }

    private void TryInitNativeRnnoise()
    {
        try
        {
            if (NativeLibrary.TryLoad("rnnoise", out _))
            {
                _rnnoiseState = rnnoise_create(IntPtr.Zero);
            }
        }
        catch
        {
            _rnnoiseState = IntPtr.Zero;
        }
    }

    public void Reset()
    {
        _hpZ1 = 0;
        _hpZ2 = 0;
        _inFill = 0;
        _framesSeen = 0;
        _noiseInitialized = false;
        _gateEnv = 1f;
        _rnFill = 0;
        Array.Clear(_inRing);
        Array.Clear(_outOla);
        Array.Clear(_noisePsd);
        Array.Fill(_prevGain, 1.0f);
    }

    /// <summary>Processes mono float samples in-place in range [-1, 1].</summary>
    public void ProcessInPlace(Span<float> samples)
    {
        if (samples.Length == 0) return;

        // 1. High-Pass Filter (80 Hz)
        if (EnableHighPass)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                float x = samples[i];
                float y = _b0 * x + _hpZ1;
                _hpZ1 = _b1 * x - _a1 * y + _hpZ2;
                _hpZ2 = _b2 * x - _a2 * y;
                samples[i] = y;
            }
        }

        // 2. Noise Suppression (Native RNNoise if present, otherwise built-in Spectral Wiener)
        if (EnableNoiseSuppression)
        {
            if (_rnnoiseState != IntPtr.Zero)
                ProcessNativeRnnoise(samples);
            else
                ProcessSpectralWiener(samples);
        }

        // 3. Smooth Noise Gate
        if (EnableNoiseGate)
        {
            float threshLin = MathF.Pow(10f, NoiseGateThresholdDb / 20f);
            double sumSq = 0;
            for (int i = 0; i < samples.Length; i++) sumSq += samples[i] * samples[i];
            float rms = MathF.Sqrt((float)(sumSq / samples.Length));
            float target = rms >= threshLin ? 1f : 0.03f;
            float coeff = target > _gateEnv ? 0.25f : 0.04f;
            for (int i = 0; i < samples.Length; i++)
            {
                _gateEnv += (target - _gateEnv) * coeff;
                samples[i] *= _gateEnv;
            }
        }

        // 4. Gain + Soft-Knee Limiter (tanh saturation above 0.85)
        float g = Math.Clamp(Gain, 0f, 6f);
        for (int i = 0; i < samples.Length; i++)
        {
            float v = samples[i] * g;
            float abs = MathF.Abs(v);
            if (abs > 0.85f)
            {
                float sign = v >= 0f ? 1f : -1f;
                v = sign * (0.85f + 0.145f * MathF.Tanh((abs - 0.85f) / 0.15f));
            }
            samples[i] = Math.Clamp(v, -1f, 1f);
        }
    }

    private void ProcessNativeRnnoise(Span<float> samples)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            _rnInBuf[_rnFill] = samples[i] * 32768f;
            samples[i] = _rnOutBuf[_rnFill] / 32768f;
            _rnFill++;
            if (_rnFill == 480)
            {
                unsafe
                {
                    fixed (float* pIn = _rnInBuf)
                    fixed (float* pOut = _rnOutBuf)
                    {
                        rnnoise_process_frame(_rnnoiseState, pOut, pIn);
                    }
                }
                _rnFill = 0;
            }
        }
    }

    private void ProcessSpectralWiener(Span<float> samples)
    {
        int pos = 0;
        while (pos < samples.Length)
        {
            int take = Math.Min(HopSize - _inFill, samples.Length - pos);
            // Shift new samples into second half of _inRing while emitting from first half of _outOla
            for (int i = 0; i < take; i++)
            {
                _inRing[HopSize + _inFill] = samples[pos + i];
                samples[pos + i] = _outOla[_inFill];
                _inFill++;
            }
            pos += take;

            if (_inFill == HopSize)
            {
                ProcessFftHop();
                // Shift rings by HopSize
                Buffer.BlockCopy(_inRing, HopSize * sizeof(float), _inRing, 0, HopSize * sizeof(float));
                Buffer.BlockCopy(_outOla, HopSize * sizeof(float), _outOla, 0, HopSize * sizeof(float));
                Array.Clear(_outOla, HopSize, HopSize);
                _inFill = 0;
            }
        }
    }

    private void ProcessFftHop()
    {
        for (int i = 0; i < FftSize; i++)
            _fftBuf[i] = new Complex(_inRing[i] * _window[i], 0);

        FftInPlace(_fftBuf, inverse: false);

        // Compute bin power and estimate stationary background noise floor
        double totalPower = 0;
        double noisePowerSum = 0;
        for (int k = 0; k < NumBins; k++)
        {
            float p = (float)(_fftBuf[k].Real * _fftBuf[k].Real + _fftBuf[k].Imaginary * _fftBuf[k].Imaginary);
            totalPower += p;

            if (!_noiseInitialized)
            {
                _noisePsd[k] = p;
            }
            else if (_framesSeen < 12)
            {
                _noisePsd[k] = _noisePsd[k] * 0.8f + p * 0.2f;
            }
            else
            {
                // Asymmetric minimum-tracking noise estimator:
                // adapts quickly downward to true floor, very slowly upward only when close to noise floor
                if (p < _noisePsd[k])
                    _noisePsd[k] = _noisePsd[k] * 0.88f + p * 0.12f;
                else if (p < _noisePsd[k] * 2.2f)
                    _noisePsd[k] = _noisePsd[k] * 0.992f + p * 0.008f;
            }
            noisePowerSum += _noisePsd[k];
        }
        _noiseInitialized = true;
        _framesSeen++;

        // Broad speech presence probability
        double frameSnr = totalPower / (noisePowerSum + 1e-10);
        float minGain = frameSnr > 2.5 ? 0.12f : 0.06f;

        for (int k = 0; k < NumBins; k++)
        {
            float p = (float)(_fftBuf[k].Real * _fftBuf[k].Real + _fftBuf[k].Imaginary * _fftBuf[k].Imaginary);
            float n = _noisePsd[k] * 1.45f + 1e-10f; // slight over-subtraction removes musical fan hiss
            float postSnr = MathF.Max(p / n - 1f, 0f);
            float targetGain = postSnr / (postSnr + 1f);
            targetGain = Math.Clamp(targetGain, minGain, 1f);

            // Temporal gain smoothing eliminates musical noise artifacts
            float smooth = targetGain > _prevGain[k] ? 0.55f : 0.25f;
            float g = _prevGain[k] + (targetGain - _prevGain[k]) * smooth;
            _prevGain[k] = g;

            _fftBuf[k] *= g;
            if (k > 0 && k < FftSize / 2)
                _fftBuf[FftSize - k] = Complex.Conjugate(_fftBuf[k]);
        }

        FftInPlace(_fftBuf, inverse: true);

        for (int i = 0; i < FftSize; i++)
            _outOla[i] += (float)_fftBuf[i].Real * _window[i];
    }

    private static void FftInPlace(Complex[] buffer, bool inverse)
    {
        int n = buffer.Length;
        int j = 0;
        for (int i = 1; i < n; i++)
        {
            int bit = n >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i < j) (buffer[i], buffer[j]) = (buffer[j], buffer[i]);
        }

        double sign = inverse ? 2.0 * Math.PI : -2.0 * Math.PI;
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = sign / len;
            var wlen = new Complex(Math.Cos(ang), Math.Sin(ang));
            int half = len >> 1;
            for (int i = 0; i < n; i += len)
            {
                Complex w = Complex.One;
                for (int k = 0; k < half; k++)
                {
                    Complex u = buffer[i + k];
                    Complex v = buffer[i + k + half] * w;
                    buffer[i + k] = u + v;
                    buffer[i + k + half] = u - v;
                    w *= wlen;
                }
            }
        }

        if (inverse)
        {
            double invN = 1.0 / n;
            for (int i = 0; i < n; i++)
                buffer[i] *= invN;
        }
    }

    [DllImport("rnnoise", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr rnnoise_create(IntPtr model);

    [DllImport("rnnoise", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rnnoise_destroy(IntPtr st);

    [DllImport("rnnoise", CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe float rnnoise_process_frame(IntPtr st, float* output, float* input);

    public void Dispose()
    {
        if (_rnnoiseState != IntPtr.Zero)
        {
            try { rnnoise_destroy(_rnnoiseState); } catch { }
            _rnnoiseState = IntPtr.Zero;
        }
    }
}
