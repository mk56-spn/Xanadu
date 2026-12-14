using NUnit.Framework;

namespace Xanadu.Audio.Tests;

[TestFixture]
public sealed class VoicePoolAndAnalysisTests
{
    private const int Rate = 48000;

    [Test]
    public void VoicePoolSupportsHighPolyphonyCutGroupsStealingDedupAndDelayedPlayAt()
    {
        using AudioEngine engine = AudioEngine.Create(new AudioEngineOptions
        {
            Backend = AudioBackend.Null,
            SampleRate = Rate,
            EnableMasterLimiter = true,
        });
        using AudioBus sfx = engine.CreateBus("BMS", volume: 1f, maxVoices: 128);
        byte[] wav = AudioEngineTests.MakeStereoWav(0.3, 880f, 0.5f, Rate);
        using AudioSample? sample = engine.LoadSample(wav);
        Assert.That(sample, Is.Not.Null);

        // 128 concurrent voices
        for (int i = 0; i < 128; i++)
            sfx.Play(sample!, volume: 0.1f);
        Assert.That(sfx.ActiveVoices, Is.EqualTo(128));
        sfx.StopAll();
        Assert.That(sfx.ActiveVoices, Is.EqualTo(0));

        // Cut group chokes previous voice
        sfx.Play(sample!, cutGroup: 7);
        sfx.Play(sample!, cutGroup: 7);
        engine.Step(480); // 10 ms > 2.5 ms choke fade-out
        Assert.That(sfx.ActiveVoices, Is.EqualTo(1));
        sfx.StopAll();

        // Micro-window deduplication suppresses duplicate hits within 10 ms
        sfx.Play(sample!, dedupWindowMs: 10d);
        sfx.Play(sample!, dedupWindowMs: 10d);
        Assert.That(sfx.ActiveVoices, Is.EqualTo(1));
        sfx.StopAll();

        // Priority stealing respects MaxVoices
        sfx.MaxVoices = 2;
        sfx.Play(sample!, priority: 10);
        sfx.Play(sample!, priority: 10);
        sfx.Play(sample!, priority: 1); // lower priority cannot steal
        Assert.That(sfx.ActiveVoices, Is.EqualTo(2));
        sfx.StopAll();

        // Sample-accurate PlayAt delayed trigger
        sfx.PlayAt(sample!, delaySeconds: 0.05); // 2400 frames delay
        float[] before = new float[2400 * 2];
        engine.Step(2400, before);
        float maxBefore = 0f;
        foreach (float f in before)
            maxBefore = Math.Max(maxBefore, MathF.Abs(f));
        Assert.That(maxBefore, Is.EqualTo(0f));

        float[] after = new float[2400 * 2];
        engine.Step(2400, after);
        float maxAfter = 0f;
        foreach (float f in after)
            maxAfter = Math.Max(maxAfter, MathF.Abs(f));
        Assert.That(maxAfter, Is.GreaterThan(0.2f));
    }

    [Test]
    public void EbuR128LoudnessMatchesReferenceSineAndStreamingAnalyzersWork()
    {
        // Dual-mono full-scale 1 kHz stereo sine wave is ~ 0.00 LUFS under BS.1770-4 (L^2 + R^2 = 1.0, +0.69 dB K-weight)
        byte[] loudWav = AudioEngineTests.MakeStereoWav(1.2, 1000f, 1.0f, Rate);
        byte[] quietWav = AudioEngineTests.MakeStereoWav(1.2, 1000f, 0.25f, Rate);

        LoudnessReport? loud = AudioLoudness.Measure(loudWav);
        LoudnessReport? quiet = AudioLoudness.Measure(quietWav);
        Assert.That(loud, Is.Not.Null);
        Assert.That(quiet, Is.Not.Null);
        Assert.That(loud!.Value.IntegratedLufs, Is.EqualTo(0.0).Within(0.3));
        // 0.25 amplitude = -12.04 dB quieter
        Assert.That(loud.Value.IntegratedLufs - quiet!.Value.IntegratedLufs, Is.EqualTo(12.04).Within(0.5));
        Assert.That(loud.Value.RecommendedGainDb(-14.0), Is.LessThan(-9.0));

        // Streaming WaveformAnalyzer & SpectrumAnalyzer on AudioStreamDecoder
        using AudioStreamDecoder? wfDec = AudioStreamDecoder.OpenMemory(loudWav, 22050, 1);
        Assert.That(wfDec, Is.Not.Null);
        WaveformData wf = WaveformAnalyzer.Analyze(wfDec!);
        Assert.That(wf.DurationMs, Is.EqualTo(1200).Within(20));
        Assert.That(wf.Average(WaveformBand.Mid, 100, 1100), Is.GreaterThan(0.1f));

        using AudioStreamDecoder? spDec = AudioStreamDecoder.OpenMemory(loudWav, 22050, 1);
        Assert.That(spDec, Is.Not.Null);
        SpectrumData sp = SpectrumAnalyzer.Analyze(spDec!);
        Assert.That(sp.FrameCount, Is.GreaterThan(40));
    }
}
