using System.Linq;
using NUnit.Framework;

namespace Xanadu.Audio.Tests;

/// <summary>What the engine mixes, without a device: levels, places, fades and starts, each to the sample.</summary>
[TestFixture]
public sealed class MixerTests
{
    private const int Rate = 48000;

    private static AudioEngine Engine() => AudioEngine.Create(new AudioEngineOptions { Backend = AudioBackend.Null, SampleRate = Rate, EnableMasterLimiter = false });

    /// <summary>A sound that is <paramref name="level"/> in every sample, so that what is mixed is its gain.</summary>
    private static byte[] Flat(double seconds, float level = 0.5f)
    {
        byte[] wav = AudioEngineTests.MakeStereoWav(seconds, 0f);
        for (int i = 44; i < wav.Length; i += 2)
            BitConverter.TryWriteBytes(wav.AsSpan(i), (short)MathF.Round(level * 32768f));
        return wav;
    }

    /// <summary>The next <paramref name="frames"/> of the left side and the right, mixed in uneven blocks as a device might ask for them.</summary>
    private static (float[] Left, float[] Right) Mix(AudioEngine engine, int frames)
    {
        float[] all = new float[frames * 2];
        int[] blocks = [256, 1, 777, 64, 480];
        for (int done = 0, b = 0; done < frames; b++)
        {
            int block = Math.Min(blocks[b % blocks.Length], frames - done);
            engine.Step(block, all.AsSpan(done * 2, block * 2));
            done += block;
        }
        return ([.. all.Where((_, i) => i % 2 == 0)], [.. all.Where((_, i) => i % 2 == 1)]);
    }

    private static int First(float[] mixed) => Array.FindIndex(mixed, s => s != 0f);

    [Test]
    public void VolumesOfTheSoundItsBusAndTheMasterMultiply()
    {
        using AudioEngine engine = Engine();
        using AudioBus effects = engine.CreateBus("Effects", 0.5f);
        using AudioSample sound = engine.LoadSample(Flat(1))!;
        engine.MasterBus.Volume = 0.8f;
        effects.Play(sound, volume: 0.25f);
        Assert.That(Mix(engine, 1000).Left, Is.All.EqualTo(0.5f * 0.5f * 0.8f * 0.25f).Within(1e-6f));
        effects.Muted = true;
        Assert.That(Mix(engine, 1000).Left, Is.All.Zero);
        effects.Muted = false;
        Assert.That(Mix(engine, 1000).Left, Is.All.EqualTo(0.05f).Within(1e-6f), "muted, it ran on");
    }

    [TestCase(-1f), TestCase(-0.4f), TestCase(0f), TestCase(0.7f), TestCase(1f)]
    public void PanKeepsThePowerWhateverTheSide(float pan)
    {
        using AudioEngine engine = Engine();
        using AudioSample sound = engine.LoadSample(Flat(1))!;
        engine.MasterBus.Play(sound, pan: pan);
        (float[] left, float[] right) = Mix(engine, 500);
        double angle = (pan + 1) * Math.PI / 4;
        Assert.That(left, Is.All.EqualTo(0.5 * Math.Sqrt(2) * Math.Cos(angle)).Within(1e-5));
        Assert.That(right, Is.All.EqualTo(0.5 * Math.Sqrt(2) * Math.Sin(angle)).Within(1e-5));
    }

    [Test]
    public void AVoiceFadesInChangesAndFadesOutToTheSample()
    {
        using AudioEngine engine = Engine();
        using AudioSample sound = engine.LoadSample(Flat(0.01))!;
        engine.MasterBus.Play(sound, new AudioPlayOptions(Id: 7, Loop: true, FadeInSeconds: 0.05));
        float[] rise = Mix(engine, 4800).Left;
        for (int i = 0; i < rise.Length; i++)
            Assert.That(rise[i], Is.EqualTo(0.5f * Math.Min(1f, (i + 1) / 2400f)).Within(1e-5f), $"rising, sample {i}");
        Assert.That(engine.SetVoice(7, 0.2f, 1f, 0f, 0.1), Is.True);
        float[] change = Mix(engine, 4800).Left;
        Assert.That(change[2399], Is.EqualTo(0.5f * 0.6f).Within(1e-5f));
        Assert.That(change[^1], Is.EqualTo(0.5f * 0.2f).Within(1e-5f));
        engine.StopVoice(7, 0.02);
        float[] fall = Mix(engine, 2000).Left;
        for (int i = 0; i < fall.Length; i++)
            Assert.That(fall[i], Is.EqualTo(0.1f * Math.Max(0f, (960 - i) / 960f)).Within(1e-5f), $"falling, sample {i}");
        Assert.That(engine.SetVoice(7, 1f, 1f, 0f, 0), Is.False, "it has ended");
    }

    [Test]
    public void ALoopGoesOnFromItsEndWithoutAStep()
    {
        using AudioEngine engine = Engine();
        // 100 whole waves, at a pitch that never lands on the last sample.
        using AudioSample sound = engine.LoadSample(AudioEngineTests.MakeStereoWav(0.1, 1000f))!;
        engine.MasterBus.Play(sound, new AudioPlayOptions(Pitch: 1.37f, Loop: true));
        float[] mixed = Mix(engine, Rate).Left;
        float steepest = 0.5f * 2f * MathF.PI * 1000f / Rate * 1.37f;
        Assert.That(mixed.Zip(mixed.Skip(1), (a, b) => MathF.Abs(a - b)).Max(), Is.LessThan(steepest * 1.01f));
        Assert.That(mixed[^2000..].Max(), Is.EqualTo(0.5f).Within(0.01f));
    }

    [TestCase(1.0), TestCase(1.5)]
    public void ASoundAskedForAtATimeOfTheTrackStartsOnItsSample(double rate)
    {
        using AudioEngine engine = Engine();
        using AudioBus music = engine.CreateBus("Music"), effects = engine.CreateBus("Effects");
        using AudioTrack track = engine.LoadTrack(Flat(3), music)!;
        using AudioSample sound = engine.LoadSample(Flat(0.01))!;
        music.Muted = true;
        track.SetSpeed(rate, changesPitch: true);
        track.PlayFrom(-0.05);
        effects.Play(sound, new AudioPlayOptions(OnTrack: track, TrackSeconds: 0.75));
        effects.Play(sound, new AudioPlayOptions(OnTrack: track, TrackSeconds: -0.02));
        float[] mixed = Mix(engine, 40000).Left;
        Assert.That(First(mixed), Is.EqualTo(1440), "in the lead-in");
        int second = 1440 + 480 + First(mixed[(1440 + 480)..]);
        Assert.That(second, Is.EqualTo(2400 + 0.75 * Rate / rate).Within(rate == 1.0 ? 0 : 1));
    }

    [Test]
    public void AWaitingSoundFollowsPausesAndSeeksAndIsDroppedWithItsTrack()
    {
        using AudioEngine engine = Engine();
        using AudioBus music = engine.CreateBus("Music");
        AudioTrack track = engine.LoadTrack(Flat(3), music)!;
        using AudioSample sound = engine.LoadSample(Flat(0.01))!;
        music.Muted = true;
        track.Play();
        void Ask(double at) => engine.MasterBus.Play(sound, new AudioPlayOptions(OnTrack: track, TrackSeconds: at));
        Ask(0.5);
        Mix(engine, 4800);
        track.Pause();
        Assert.That(Mix(engine, Rate).Left, Is.All.Zero, "paused");
        track.Play();
        track.Seek(0.4);
        Assert.That(First(Mix(engine, 9600).Left), Is.EqualTo(4800), "after a seek");
        Ask(0.55); // it is 0.6 now
        Assert.That(First(Mix(engine, 9600).Left), Is.Zero, "a little late: at once");
        Ask(0.55);
        Assert.That(Mix(engine, 9600).Left, Is.All.Zero, "too late");
        Ask(1.5);
        track.Dispose();
        Assert.That(Mix(engine, 2 * Rate).Left, Is.All.Zero, "its track is gone");
    }

    [Test]
    public void ABusIsLoweredWhileAnotherIsHeard()
    {
        using AudioEngine engine = Engine();
        using AudioBus music = engine.CreateBus("Music"), voices = engine.CreateBus("Voices");
        using AudioSample song = engine.LoadSample(Flat(5))!, voice = engine.LoadSample(Flat(0.5, 0.25f))!;
        music.Duck(voices, gain: 0.2f, attack: 0.1, hold: 0.05, release: 0.25);
        music.Play(song);
        voices.PlayAt(voice, 0.25);
        float[] mixed = Mix(engine, 2 * Rate).Left;
        float At(double seconds) => mixed[(int)(seconds * Rate)];
        Assert.That(At(0.2), Is.EqualTo(0.5f).Within(1e-5f));
        Assert.That(At(0.3), Is.EqualTo(0.5f * 0.6f + 0.25f).Within(1e-3f), "half way down");
        Assert.That(At(0.6), Is.EqualTo(0.5f * 0.2f + 0.25f).Within(1e-5f), "down");
        Assert.That(At(0.79), Is.EqualTo(0.5f * 0.2f).Within(1e-5f), "held");
        Assert.That(At(0.925), Is.EqualTo(0.5f * 0.6f).Within(1e-3f), "half way up");
        Assert.That(At(1.2), Is.EqualTo(0.5f).Within(1e-5f));
    }

    [Test]
    public void SoundsThatWaitTakeNoPlaceFromThoseHeard()
    {
        using AudioEngine engine = Engine();
        using AudioBus bus = engine.CreateBus("Few", maxVoices: 2);
        using AudioSample sound = engine.LoadSample(Flat(0.1, 0.1f))!;
        for (int i = 0; i < 5; i++)
            bus.PlayAt(sound, 0.2);
        bus.Play(sound);
        bus.Play(sound);
        float[] mixed = Mix(engine, Rate / 2).Left;
        Assert.That(mixed[100], Is.EqualTo(0.2f).Within(1e-4f));
        Assert.That(mixed[(int)(0.25 * Rate)], Is.EqualTo(0.5f).Within(1e-4f));
    }
}
