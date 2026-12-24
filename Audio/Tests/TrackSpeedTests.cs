using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace Xanadu.Audio.Tests;

/// <summary>A track played faster or slower: the clock must say what is heard, and the pitch must move only when asked to.</summary>
[TestFixture]
public sealed class TrackSpeedTests
{
    private const int SampleRate = 48000;
    private const int Chunk = 192;

    private static AudioEngine CreateNullEngine() =>
        AudioEngine.Create(new AudioEngineOptions
        {
            Backend = AudioBackend.Null,
            SampleRate = SampleRate,
            TargetPeriodMs = 4,
            EnableMasterLimiter = false,
        });

    private static byte[] MakeWav(double seconds, Func<double, double> sample)
    {
        int frames = (int)(seconds * SampleRate);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII);
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * 4);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(SampleRate);
        writer.Write(SampleRate * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(frames * 4);
        for (int i = 0; i < frames; i++)
        {
            short pcm = (short)(sample((double)i / SampleRate) * 32767);
            writer.Write(pcm);
            writer.Write(pcm);
        }

        return stream.ToArray();
    }

    /// <summary>A short burst of 2 kHz every half second.</summary>
    private static byte[] MakeClicks(double seconds) => MakeWav(seconds, time =>
        time % 0.5 is var since && since < 0.01 ? 0.8 * Math.Sin(Math.PI * since / 0.01) * Math.Sin(2 * Math.PI * 2000 * since) : 0);

    private static byte[] MakeTone(double seconds) => MakeWav(seconds, time => 0.5 * Math.Sin(2 * Math.PI * 440 * time));

    /// <summary>The left channel of what is played in <paramref name="seconds"/>, with the song's time at each chunk's start.</summary>
    private static (float[] Heard, List<double> Clock) Play(AudioEngine engine, AudioTrack track, double seconds)
    {
        var heard = new List<float>();
        var clock = new List<double>();
        float[] buffer = new float[Chunk * 2];
        for (int chunk = 0; chunk < (int)(seconds * SampleRate / Chunk); chunk++)
        {
            clock.Add(track.Clock.RawPositionSeconds);
            engine.Step(Chunk, buffer);
            for (int i = 0; i < Chunk; i++)
                heard.Add(buffer[i * 2]);
        }

        return ([.. heard], clock);
    }

    /// <summary>The middle of the energy of each click heard, in the song's time as the clock had it.</summary>
    private static List<double> ClickTimes(float[] heard, List<double> clock, double speed)
    {
        const int reach = SampleRate / 20;
        var times = new List<double>();
        for (int i = 0; i < heard.Length; i++)
        {
            if (Math.Abs(heard[i]) < 0.15f)
                continue;
            double energy = 0, moment = 0;
            for (int k = Math.Max(0, i - reach); k < Math.Min(heard.Length, i + reach); k++)
                (energy, moment) = (energy + heard[k] * heard[k], moment + (double)k * heard[k] * heard[k]);
            double middle = moment / energy;
            int chunk = (int)middle / Chunk;
            times.Add(clock[chunk] + (middle - chunk * Chunk) / SampleRate * speed);
            i += 2 * reach;
        }

        return times;
    }

    private static double Frequency(ReadOnlySpan<float> heard)
    {
        int crossings = 0;
        for (int i = 1; i < heard.Length; i++)
            crossings += heard[i - 1] < 0 && heard[i] >= 0 ? 1 : 0;
        return (double)crossings * SampleRate / heard.Length;
    }

    [TestCase(1.5, false)]
    [TestCase(0.75, false)]
    [TestCase(1.5, true)]
    [TestCase(0.75, true)]
    public void ClicksAreHeardWhenTheClockSays(double speed, bool changesPitch)
    {
        using AudioEngine engine = CreateNullEngine();
        using AudioTrack track = engine.LoadTrack(MakeClicks(6))!;
        track.SetSpeed(speed, changesPitch);
        track.PlayFrom(0.75);

        (float[] heard, List<double> clock) = Play(engine, track, 2);
        List<double> clicks = ClickTimes(heard, clock, speed);
        TestContext.Out.WriteLine(string.Join(" ", clicks));

        Assert.That(clock[0], Is.EqualTo(0.75).Within(1e-3));
        Assert.That(clock[^1], Is.EqualTo(0.75 + 2 * speed).Within(0.01));
        Assert.That(clicks, Has.Count.EqualTo(speed > 1 ? 6 : 3));
        for (int i = 0; i < clicks.Count; i++)
            Assert.That(clicks[i], Is.EqualTo(1 + 0.5 * i + 0.005).Within(0.004));
    }

    [TestCase(1.5, false, 440)]
    [TestCase(0.75, false, 440)]
    [TestCase(1.5, true, 660)]
    public void ThePitchMovesOnlyWhenAskedTo(double speed, bool changesPitch, double expected)
    {
        using AudioEngine engine = CreateNullEngine();
        using AudioTrack track = engine.LoadTrack(MakeTone(4))!;
        track.SetSpeed(speed, changesPitch);
        track.Play();

        (float[] heard, _) = Play(engine, track, 1.5);
        Assert.That(Frequency(heard.AsSpan(SampleRate / 4)), Is.EqualTo(expected).Within(3));
    }

    [Test]
    public void AChangeOfSpeedGoesOnFromWhereTheSongIs()
    {
        using AudioEngine engine = CreateNullEngine();
        using AudioTrack track = engine.LoadTrack(MakeClicks(12))!;
        track.Play();

        double at = 0;
        foreach ((double speed, bool changesPitch) in new[] { (1d, false), (1.5, false), (0.75, false), (1.5, true), (1.5, false), (1d, false) })
        {
            track.SetSpeed(speed, changesPitch);
            Assert.That(track.Clock.RawPositionSeconds, Is.EqualTo(at).Within(1e-3));
            (float[] heard, List<double> clock) = Play(engine, track, 1.24);
            at += 1.24 * speed;
            Assert.That(track.Clock.RawPositionSeconds, Is.EqualTo(at).Within(1e-3));
            foreach (double click in ClickTimes(heard, clock, speed))
                Assert.That(click % 0.5, Is.EqualTo(0.005).Within(0.004), $"at {speed}x");
        }
    }

    [TestCase(1.5, false)]
    [TestCase(1.5, true)]
    public void ItPlaysToTheEnd(double speed, bool changesPitch)
    {
        using AudioEngine engine = CreateNullEngine();
        using AudioTrack track = engine.LoadTrack(MakeTone(1.5))!;
        int ended = 0;
        track.OnEnded += () => ended++;
        track.SetSpeed(speed, changesPitch);
        track.Play();

        (float[] heard, _) = Play(engine, track, 0.95);
        engine.PollEvents();
        Assert.That(ended, Is.EqualTo(0));
        Assert.That(heard.AsSpan(heard.Length - Chunk).ToArray(), Has.Some.GreaterThan(0.2f));

        Play(engine, track, 0.1);
        engine.PollEvents();
        Assert.That(ended, Is.EqualTo(1));
        Assert.That(track.IsPlaying, Is.False);
        Assert.That(track.Clock.RawPositionSeconds, Is.EqualTo(1.5).Within(1e-3));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ALoopKeepsTheClockInside(bool changesPitch)
    {
        using AudioEngine engine = CreateNullEngine();
        using AudioTrack track = engine.LoadTrack(MakeClicks(4))!;
        track.SetSpeed(1.5, changesPitch);
        track.SetLoop(1.2, 2.2);
        track.PlayFrom(1.2);

        (float[] heard, List<double> clock) = Play(engine, track, 2);
        Assert.That(clock, Has.All.InRange(1.199, 2.201));
        Assert.That(clock[^1], Is.EqualTo(1.2 + 2 * 1.5 % 1).Within(0.01).Or.EqualTo(2.2).Within(0.01));
        foreach (double click in ClickTimes(heard, clock, 1.5))
            Assert.That(click % 0.5, Is.EqualTo(0.005).Within(0.004));
    }
}
