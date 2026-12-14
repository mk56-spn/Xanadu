using System.Collections.Generic;
using System.IO;

namespace Xanadu.Audio;

/// <summary>Result of an EBU R128 / ITU-R BS.1770-4 integrated loudness measurement.</summary>
public readonly record struct LoudnessReport(
    double IntegratedLufs,
    double PeakLinear,
    double PeakDbfs)
{
    /// <summary>Gain in dB required to reach <paramref name="targetLufs"/> (e.g. -14.0 LUFS), clamped to avoid clipping.</summary>
    public double RecommendedGainDb(double targetLufs = -14.0, double maxPeakDbfs = -1.0)
    {
        if (!double.IsFinite(IntegratedLufs))
            return 0d;

        double desired = targetLufs - IntegratedLufs;
        double headroom = maxPeakDbfs - PeakDbfs;
        return Math.Min(desired, headroom);
    }
}

/// <summary>
/// Streaming EBU R128 / ITU-R BS.1770-4 K-weighted gated LUFS loudness analyzer.
/// Uses a fixed 256 KB streaming buffer so even 10-minute lossless tracks use negligible RAM.
/// </summary>
public static class AudioLoudness
{
    private const int AnalysisRate = 48000;
    private const int ChunkFrames = 32768; // ~256 KB stereo float buffer

    public static LoudnessReport? MeasureFile(string path)
    {
        using AudioStreamDecoder? decoder = AudioStreamDecoder.OpenFile(path, AnalysisRate, 2);
        return decoder is null ? null : Measure(decoder);
    }

    public static LoudnessReport? Measure(Stream stream)
    {
        using AudioStreamDecoder? decoder = AudioStreamDecoder.OpenStream(stream, AnalysisRate, 2);
        return decoder is null ? null : Measure(decoder);
    }

    public static LoudnessReport? Measure(ReadOnlySpan<byte> data)
    {
        using AudioStreamDecoder? decoder = AudioStreamDecoder.OpenMemory(data, AnalysisRate, 2);
        return decoder is null ? null : Measure(decoder);
    }

    public static LoudnessReport Measure(AudioStreamDecoder decoder)
    {
        int rate = Math.Max(1, decoder.SampleRate);
        int channels = Math.Clamp(decoder.Channels, 1, 2);
        int blockFrames = rate * 400 / 1000; // 400 ms BS.1770 gating block
        int stepFrames = rate * 100 / 1000;  // 100 ms hop (75% overlap)

        var preL = KWeightFilter.HighShelf(rate);
        var preR = KWeightFilter.HighShelf(rate);
        var rlbL = KWeightFilter.HighPass(rate);
        var rlbR = KWeightFilter.HighPass(rate);

        var ringEnergy = new double[blockFrames];
        int ringIdx = 0;
        long totalFrames = 0;
        double runningEnergy = 0d;
        double peak = 0d;
        var blockLoudness = new List<double>();
        var blockMeanSq = new List<double>();

        float[] buffer = new float[ChunkFrames * channels];
        while (true)
        {
            int frames = decoder.ReadFrames(buffer);
            if (frames <= 0)
                break;

            for (int i = 0; i < frames; i++)
            {
                float l = buffer[i * channels];
                float r = channels == 2 ? buffer[i * channels + 1] : l;

                double absPeak = Math.Max(Math.Abs(l), Math.Abs(r));
                if (absPeak > peak)
                    peak = absPeak;

                double kl = rlbL.Next(preL.Next(l));
                double kr = rlbR.Next(preR.Next(r));
                double sampleEnergy = kl * kl + kr * kr;

                runningEnergy -= ringEnergy[ringIdx];
                ringEnergy[ringIdx] = sampleEnergy;
                runningEnergy += sampleEnergy;
                if (++ringIdx == blockFrames)
                    ringIdx = 0;

                totalFrames++;
                if (totalFrames >= blockFrames && (totalFrames - blockFrames) % stepFrames == 0)
                {
                    double meanSq = Math.Max(0d, runningEnergy / blockFrames);
                    double lufs = -0.691 + 10.0 * Math.Log10(Math.Max(meanSq, 1e-12));
                    if (lufs > -70.0) // Absolute gate (-70 LKFS)
                    {
                        blockLoudness.Add(lufs);
                        blockMeanSq.Add(meanSq);
                    }
                }
            }
        }

        double peakDbfs = peak > 1e-12 ? 20.0 * Math.Log10(peak) : double.NegativeInfinity;
        if (blockMeanSq.Count == 0)
            return new LoudnessReport(double.NegativeInfinity, peak, peakDbfs);

        double ungatedSum = 0d;
        for (int i = 0; i < blockMeanSq.Count; i++)
            ungatedSum += blockMeanSq[i];

        double ungatedLufs = -0.691 + 10.0 * Math.Log10(Math.Max(ungatedSum / blockMeanSq.Count, 1e-12));
        double relativeGate = ungatedLufs - 10.0;

        double gatedSum = 0d;
        int gatedCount = 0;
        for (int i = 0; i < blockMeanSq.Count; i++)
        {
            if (blockLoudness[i] > relativeGate)
            {
                gatedSum += blockMeanSq[i];
                gatedCount++;
            }
        }

        double integrated = gatedCount > 0
            ? -0.691 + 10.0 * Math.Log10(Math.Max(gatedSum / gatedCount, 1e-12))
            : double.NegativeInfinity;

        return new LoudnessReport(integrated, peak, peakDbfs);
    }

    /// <summary>Measures integrated LUFS directly from mono or interleaved stereo float samples.</summary>
    public static LoudnessReport MeasureSamples(ReadOnlySpan<float> samples, int sampleRate, int channels = 1)
    {
        int rate = Math.Max(1, sampleRate);
        int ch = Math.Clamp(channels, 1, 2);
        int total = samples.Length / ch;
        int blockFrames = Math.Max(1, rate * 400 / 1000);
        int stepFrames = Math.Max(1, rate * 100 / 1000);

        var preL = KWeightFilter.HighShelf(rate);
        var preR = KWeightFilter.HighShelf(rate);
        var rlbL = KWeightFilter.HighPass(rate);
        var rlbR = KWeightFilter.HighPass(rate);

        var ringEnergy = new double[blockFrames];
        int ringIdx = 0;
        double runningEnergy = 0d;
        double peak = 0d;
        var blockLoudness = new List<double>();
        var blockMeanSq = new List<double>();

        for (int i = 0; i < total; i++)
        {
            float l = samples[i * ch];
            float r = ch == 2 ? samples[i * ch + 1] : l;
            peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));

            double kl = rlbL.Next(preL.Next(l));
            double kr = rlbR.Next(preR.Next(r));
            double e = kl * kl + kr * kr;

            runningEnergy -= ringEnergy[ringIdx];
            ringEnergy[ringIdx] = e;
            runningEnergy += e;
            if (++ringIdx == blockFrames)
                ringIdx = 0;

            int done = i + 1;
            if (done >= blockFrames && (done - blockFrames) % stepFrames == 0)
            {
                double meanSq = Math.Max(0d, runningEnergy / blockFrames);
                double lufs = -0.691 + 10.0 * Math.Log10(Math.Max(meanSq, 1e-12));
                if (lufs > -70.0)
                {
                    blockLoudness.Add(lufs);
                    blockMeanSq.Add(meanSq);
                }
            }
        }

        double peakDbfs = peak > 1e-12 ? 20.0 * Math.Log10(peak) : double.NegativeInfinity;
        if (blockMeanSq.Count == 0)
            return new LoudnessReport(double.NegativeInfinity, peak, peakDbfs);

        double ungatedSum = 0d;
        foreach (double m in blockMeanSq)
            ungatedSum += m;
        double relativeGate = -0.691 + 10.0 * Math.Log10(Math.Max(ungatedSum / blockMeanSq.Count, 1e-12)) - 10.0;

        double gatedSum = 0d;
        int gatedCount = 0;
        for (int i = 0; i < blockMeanSq.Count; i++)
        {
            if (blockLoudness[i] > relativeGate)
            {
                gatedSum += blockMeanSq[i];
                gatedCount++;
            }
        }

        double integrated = gatedCount > 0
            ? -0.691 + 10.0 * Math.Log10(Math.Max(gatedSum / gatedCount, 1e-12))
            : double.NegativeInfinity;

        return new LoudnessReport(integrated, peak, peakDbfs);
    }

    private struct KWeightFilter
    {
        private double _b0, _b1, _b2, _a1, _a2, _z1, _z2;

        // ITU-R BS.1770-4 Stage 1: +4 dB high-shelf at 1681.97 Hz
        public static KWeightFilter HighShelf(int sampleRate)
        {
            const double db = 3.999843853973347;
            const double f0 = 1681.974450955533;
            const double q = 0.7071752369554196;
            double k = Math.Tan(Math.PI * f0 / sampleRate);
            double vh = Math.Pow(10.0, db / 20.0);
            double vb = Math.Pow(vh, 0.4996667741545416);
            double a0 = 1.0 + k / q + k * k;
            return new KWeightFilter
            {
                _b0 = (vh + vb * k / q + k * k) / a0,
                _b1 = 2.0 * (k * k - vh) / a0,
                _b2 = (vh - vb * k / q + k * k) / a0,
                _a1 = 2.0 * (k * k - 1.0) / a0,
                _a2 = (1.0 - k / q + k * k) / a0,
            };
        }

        // ITU-R BS.1770-4 Stage 2: Revised Low-frequency B-weighting (RLB) high-pass at 38.135 Hz
        public static KWeightFilter HighPass(int sampleRate)
        {
            const double f0 = 38.13547087602444;
            const double q = 0.5003270373238773;
            double k = Math.Tan(Math.PI * f0 / sampleRate);
            double a0 = 1.0 + k / q + k * k;
            return new KWeightFilter
            {
                _b0 = 1.0,
                _b1 = -2.0,
                _b2 = 1.0,
                _a1 = 2.0 * (k * k - 1.0) / a0,
                _a2 = (1.0 - k / q + k * k) / a0,
            };
        }

        public double Next(double x)
        {
            double y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            return y;
        }
    }
}
