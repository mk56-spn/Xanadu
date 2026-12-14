namespace Xanadu.Audio;

/// <summary>
/// Lock-free real-time audio tap attached to any <see cref="AudioBus"/> or <see cref="AudioTrack"/>.
/// Provides zero-allocation stereo peak/RMS metering and live FFT spectrum analysis
/// (replaces BASS_ChannelGetData / BASS_ChannelGetLevelEx).
/// </summary>
public sealed unsafe class AudioTap
{
    private const int FftSize = 1024;
    private static readonly float[] HannWindow = BuildHannWindow(FftSize);

    private readonly nint _handle;
    private readonly bool _isTrack;
    private readonly float[] _real = new float[FftSize];
    private readonly float[] _imag = new float[FftSize];

    internal AudioTap(nint handle, bool isTrack)
    {
        _handle = handle;
        _isTrack = isTrack;
    }

    /// <summary>Reads the latest stereo peak and mono RMS levels (0..1+) without allocating.</summary>
    public void GetLevels(out float leftPeak, out float rightPeak, out float rms)
    {
        NativeInterop.XaTapLevels levels = default;
        if (_isTrack)
            NativeInterop.TrackGetTapLevels(_handle, &levels);
        else
            NativeInterop.BusGetTapLevels(_handle, &levels);

        leftPeak = levels.LeftPeak;
        rightPeak = levels.RightPeak;
        rms = levels.Rms;
    }

    /// <summary>Reads the most recent mono PCM samples from the lock-free ring buffer.</summary>
    public int ReadSamples(Span<float> destination)
    {
        if (destination.IsEmpty)
            return 0;

        fixed (float* ptr = destination)
        {
            uint read = _isTrack
                ? NativeInterop.TrackReadTapMono(_handle, ptr, (uint)destination.Length)
                : NativeInterop.BusReadTapMono(_handle, ptr, (uint)destination.Length);
            return (int)read;
        }
    }

    /// <summary>
    /// Computes live FFT magnitudes (linear 0..1+) into <paramref name="bins"/> (up to 512 bins).
    /// Zero heap allocations per call.
    /// </summary>
    public void GetSpectrum(Span<float> bins)
    {
        if (bins.IsEmpty)
            return;

        fixed (float* ptr = _real)
        {
            if (_isTrack)
                NativeInterop.TrackReadTapMono(_handle, ptr, FftSize);
            else
                NativeInterop.BusReadTapMono(_handle, ptr, FftSize);
        }

        for (int i = 0; i < FftSize; i++)
        {
            _real[i] *= HannWindow[i];
            _imag[i] = 0f;
        }

        Fft(_real, _imag);

        int half = FftSize / 2;
        const float norm = FftSize / 4f;
        int outCount = bins.Length;
        for (int i = 0; i < outCount; i++)
        {
            int lo = i * half / outCount;
            int hi = Math.Max(lo, (i + 1) * half / outCount - 1);
            float peak = 0f;
            for (int k = lo; k <= hi; k++)
            {
                float mag = MathF.Sqrt(_real[k] * _real[k] + _imag[k] * _imag[k]) / norm;
                if (mag > peak)
                    peak = mag;
            }

            bins[i] = peak;
        }
    }

    private static float[] BuildHannWindow(int size)
    {
        float[] w = new float[size];
        for (int i = 0; i < size; i++)
            w[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * i / (size - 1));
        return w;
    }

    internal static void Fft(float[] real, float[] imag)
    {
        int n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            float angle = -2f * MathF.PI / len;
            float sr = MathF.Cos(angle);
            float si = MathF.Sin(angle);
            for (int start = 0; start < n; start += len)
            {
                float wr = 1f, wi = 0f;
                int half = len / 2;
                for (int k = 0; k < half; k++)
                {
                    int even = start + k;
                    int odd = even + half;
                    float tr = real[odd] * wr - imag[odd] * wi;
                    float ti = real[odd] * wi + imag[odd] * wr;
                    real[odd] = real[even] - tr;
                    imag[odd] = imag[even] - ti;
                    real[even] += tr;
                    imag[even] += ti;
                    (wr, wi) = (wr * sr - wi * si, wr * si + wi * sr);
                }
            }
        }
    }
}
