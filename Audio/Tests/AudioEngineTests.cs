using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace Xanadu.Audio.Tests;

[TestFixture]
public sealed class AudioEngineTests
{
    private const int Rate = 48000;

    internal static byte[] MakeStereoWav(double durationSeconds, float freqHz, float amplitude = 0.5f, int sampleRate = Rate)
    {
        int frames = (int)(durationSeconds * sampleRate);
        int dataBytes = frames * 2 * 2; // 16-bit stereo
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataBytes);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)2); // stereo
        bw.Write(sampleRate);
        bw.Write(sampleRate * 4);
        bw.Write((short)4);
        bw.Write((short)16);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);

        for (int i = 0; i < frames; i++)
        {
            float s = amplitude * MathF.Sin(2f * MathF.PI * freqHz * i / sampleRate);
            short pcm = (short)Math.Clamp(s * 32767f, short.MinValue, short.MaxValue);
            bw.Write(pcm);
            bw.Write(pcm);
        }

        return ms.ToArray();
    }

    private static AudioEngine CreateNullEngine(bool limiter = true) =>
        AudioEngine.Create(new AudioEngineOptions
        {
            Backend = AudioBackend.Null,
            SampleRate = Rate,
            TargetPeriodMs = 4,
            EnableMasterLimiter = limiter,
        });

    [Test]
    public void NullEngineInitializesAndEnumeratesDevices()
    {
        using AudioEngine engine = CreateNullEngine();
        Assert.That(engine.ActiveBackend, Is.EqualTo(AudioBackend.Null));
        Assert.That(engine.SampleRate, Is.EqualTo(Rate));
        Assert.That(engine.BufferPeriodMs, Is.GreaterThan(0d));

        IReadOnlyList<AudioDeviceInfo> devices = AudioEngine.GetDevices(AudioBackend.Auto);
        Assert.That(devices, Is.Not.Null);
    }

    [Test]
    public void PlayFromNegativePreRollStartsAudioOnExactZeroFrame()
    {
        using AudioEngine engine = CreateNullEngine();
        using AudioBus music = engine.CreateBus("Music");
        byte[] wav = MakeStereoWav(1.0, 440f, 0.8f);
        using AudioTrack? track = engine.LoadTrack(wav, music);
        Assert.That(track, Is.Not.Null);

        track!.PlayFrom(-0.1); // 4800 frames of pre-roll
        Assert.That(track.Clock.IsPreRoll, Is.True);
        Assert.That(track.Clock.RawPositionSeconds, Is.EqualTo(-0.1).Within(1e-4));

        // Step 2400 frames (halfway through pre-roll): output must be completely silent
        float[] buf = new float[2400 * 2];
        engine.Step(2400, buf);
        Assert.That(track.Clock.RawPositionSeconds, Is.EqualTo(-0.05).Within(1e-4));
        Assert.That(MaxAbs(buf), Is.EqualTo(0f));

        // Step 4800 frames: first 2400 frames finish pre-roll (silent), next 2400 frames play audio
        float[] cross = new float[4800 * 2];
        engine.Step(4800, cross);
        Assert.That(track.Clock.IsPreRoll, Is.False);
        Assert.That(track.Clock.RawPositionSeconds, Is.EqualTo(0.05).Within(1e-4));
        Assert.That(MaxAbs(cross.AsSpan(0, 2400 * 2)), Is.EqualTo(0f));
        Assert.That(MaxAbs(cross.AsSpan(2400 * 2)), Is.GreaterThan(0.5f));
    }

    [Test]
    public void LoopMarkersAndEndedEventsFireAccurately()
    {
        using AudioEngine engine = CreateNullEngine();
        byte[] wav = MakeStereoWav(0.5, 440f);
        using var stream = new MemoryStream(wav);
        using AudioTrack? track = engine.LoadTrack(stream, AudioFormat.Wav);
        Assert.That(track, Is.Not.Null);

        int loops = 0, markers = 0, ended = 0;
        track!.OnLooped += _ => loops++;
        track.OnMarker += (_, _) => markers++;
        track.OnEnded += () => ended++;

        track.AddMarker(0.15);
        track.SetLoop(0.1, 0.2);
        track.Play();

        // Step 0.35s -> should pass marker at 0.15 and loop at 0.2 -> 0.1 -> 0.2 -> 0.1
        for (int i = 0; i < 35; i++)
            engine.Step(480);

        engine.PollEvents();
        Assert.That(loops, Is.GreaterThanOrEqualTo(2));
        Assert.That(markers, Is.GreaterThanOrEqualTo(2));
        Assert.That(ended, Is.EqualTo(0));

        // Clear loop and let track finish
        track.ClearLoop();
        for (int i = 0; i < 60; i++)
            engine.Step(480);

        engine.PollEvents();
        Assert.That(ended, Is.EqualTo(1));
        Assert.That(track.IsPlaying, Is.False);
    }

    [Test]
    public void SignalsmithStretchBypassesAtUnityAndCompensatesClockWhenActive()
    {
        using AudioEngine engine = CreateNullEngine();
        byte[] wav = MakeStereoWav(2.0, 440f, 0.6f);
        using AudioTrack? track = engine.LoadTrack(wav);
        Assert.That(track, Is.Not.Null);

        // Unity: zero stretcher latency
        Assert.That(track!.Clock.StretcherLatencySeconds, Is.EqualTo(0d));

        // Activate pitch-preserving 1.5x tempo
        track.Tempo = 1.5;
        Assert.That(track.Clock.StretcherLatencySeconds, Is.GreaterThan(0d));
        Assert.That(track.Clock.EffectiveRate, Is.EqualTo(1.5).Within(1e-6));

        track.Play();
        float[] outBuf = new float[4800 * 2]; // 0.1s wall -> 0.15s song time
        engine.Step(4800, outBuf);
        Assert.That(track.Clock.RawPositionSeconds, Is.EqualTo(0.15).Within(0.01));
        Assert.That(track.Clock.HeardPositionSeconds, Is.LessThan(track.Clock.MixedPositionSeconds));
        Assert.That(MaxAbs(outBuf), Is.GreaterThan(0.1f));

        // Return to 1.0x -> zero-latency bypass restored
        track.Tempo = 1.0;
        track.Semitones = 0.0;
        Assert.That(track.Clock.StretcherLatencySeconds, Is.EqualTo(0d));
    }

    [Test]
    public void LowPassFilterAttenuatesHighFrequenciesAndTapReadsLiveFft()
    {
        using AudioEngine engine = CreateNullEngine();
        byte[] highTone = MakeStereoWav(1.0, 6000f, 0.8f);
        using AudioTrack? track = engine.LoadTrack(highTone);
        Assert.That(track, Is.Not.Null);

        track!.Play();
        float[] unfiltered = new float[4800 * 2];
        engine.Step(4800, unfiltered);
        float peakBefore = MaxAbs(unfiltered);

        track.LowPassFilter.Set(AudioFilterType.LowPass, cutoffHz: 400f);
        float[] filtered = new float[4800 * 2];
        engine.Step(4800, filtered);
        float peakAfter = MaxAbs(filtered.AsSpan(2400 * 2));
        Assert.That(peakAfter, Is.LessThan(peakBefore * 0.15f));

        // Check live tap metering & FFT on a 1 kHz tone
        byte[] tone1k = MakeStereoWav(0.5, 1000f, 0.8f);
        using AudioTrack? toneTrack = engine.LoadTrack(tone1k);
        toneTrack!.Play();
        engine.Step(2048);

        toneTrack.Tap.GetLevels(out float lp, out float rp, out float rms);
        Assert.That(lp, Is.GreaterThan(0.5f));
        Assert.That(rp, Is.GreaterThan(0.5f));
        Assert.That(rms, Is.GreaterThan(0.3f));

        Span<float> bins = stackalloc float[512];
        toneTrack.Tap.GetSpectrum(bins);
        int peakBin = 0;
        for (int i = 1; i < bins.Length; i++)
        {
            if (bins[i] > bins[peakBin])
                peakBin = i;
        }
        // 1000 Hz / (48000 / 1024) ~= bin 21
        Assert.That(peakBin, Is.InRange(19, 24));
    }

    [Test]
    public void MasterLimiterPreventsClippingUnderHeavySumming()
    {
        using AudioEngine engine = CreateNullEngine(limiter: true);
        using AudioBus sfx = engine.CreateBus("Hitsounds", volume: 1f, maxVoices: 64);
        byte[] wav = MakeStereoWav(0.2, 440f, 0.9f);
        using AudioSample? sample = engine.LoadSample(wav);
        Assert.That(sample, Is.Not.Null);

        for (int i = 0; i < 16; i++)
            sfx.Play(sample!, volume: 1f);

        float[] outBuf = new float[2048 * 2];
        engine.Step(2048, outBuf);
        Assert.That(MaxAbs(outBuf), Is.LessThanOrEqualTo(1.0f));
        Assert.That(MaxAbs(outBuf), Is.GreaterThan(0.7f));
    }

    private static float MaxAbs(ReadOnlySpan<float> samples)
    {
        float max = 0f;
        foreach (float s in samples)
        {
            float a = MathF.Abs(s);
            if (a > max)
                max = a;
        }

        return max;
    }
}
