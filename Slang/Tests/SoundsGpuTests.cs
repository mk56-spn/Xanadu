using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Audio;
using Xanadu.Host;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// What a world's <c>engine.sound</c> and <c>engine.sources</c> sound like (Docs/xslang/frame-lists.md §7.8): a world with the host's own
/// <see cref="SpineSounds"/>, mixed without a device, 200 samples a frame.
/// </summary>
public sealed class SoundsGpuTests
{
    private const int Rate = 48000, FrameSamples = Rate / 240;
    private string _folder = "";

    [OneTimeSetUp]
    public void MakeSounds()
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        _folder = Directory.CreateTempSubdirectory("xanadu-sounds").FullName;
        Flat("click", 100, 0.5f);
        Flat("low", 3 * Rate, 0.25f);
        Flat("high", 3 * Rate, 0.5f);
        Flat("short", 240, 0.5f);
    }

    [OneTimeTearDown]
    public void DeleteSounds() => Directory.Delete(_folder, recursive: true);

    /// <summary>A sound that is <paramref name="level"/> in every sample, so that what is mixed is its gain.</summary>
    private void Flat(string name, int frames, float level)
    {
        using var file = new BinaryWriter(File.Create(Path.Combine(_folder, name + ".wav")));
        file.Write("RIFF"u8); file.Write(36 + frames * 4); file.Write("WAVEfmt "u8); file.Write(16);
        file.Write((short)1); file.Write((short)2); file.Write(Rate); file.Write(Rate * 4); file.Write((short)4); file.Write((short)16);
        file.Write("data"u8); file.Write(frames * 4);
        for (int i = 0; i < frames * 2; i++)
            file.Write((short)MathF.Round(level * 32768f));
    }

    /// <summary>Plays a game, whose frame <c>f</c> hears of the GPU's work <paramref name="late"/> frames late; what is heard, left and right.</summary>
    private (float[] Left, float[] Right) Play(string game, int frames, Func<int, int>? late = null)
    {
        string source = $"module game;\nusing engine.sound;\nusing engine.sources as sources;\nusing engine.place as place;\n" +
            string.Concat(new[] { "Click", "Low", "High", "Short" }.Select(n => $"sound {n} = \"{Path.Combine(_folder, n.ToLowerInvariant())}.wav\";\n")) + game;
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("game.xs", source)], Path.Combine(ShippedLibrary.Path, "..", "Spine")));
        float[] heard = new float[frames * FrameSamples * 2];
        FrameProbe.Play(plan, probe =>
        {
            AudioEngine? engine = null;
            using var sounds = new SpineSounds(() => engine = AudioEngine.Create(new AudioEngineOptions { Backend = AudioBackend.Null, SampleRate = Rate, EnableMasterLimiter = false }));
            sounds.Use(plan.Sounds);
            for (int f = 0; f < frames; f++)
            {
                sounds.Play(probe.World.Bridge, f);
                SpineMusicRow music = sounds.Now(Stopwatch.GetTimestamp(), 1 / 240f);
                sounds.Recording(f, music);
                SpineInput.Send(probe.World.Bridge, new SpineInputFrame([], default, [], [], [], music, []));
                probe.Frame((f + 1) / 240.0, 1 / 240.0, late?.Invoke(f) ?? 0);
                engine?.Step(FrameSamples, heard.AsSpan(f * FrameSamples * 2, FrameSamples * 2));
            }
        });
        return ([.. heard.Where((_, i) => i % 2 == 0)], [.. heard.Where((_, i) => i % 2 == 1)]);
    }

    /// <summary>What a sound asked for at 1 comes out at.</summary>
    private static float At(float level) => level * SpineSounds.Loudest;

    [TestCase(false), TestCase(true)]
    public void EverySoundPlaysOnceHoweverManyReadbacksAreMissed(bool missed)
    {
        // Three a frame in frames 5 to 64, each lane at its own volume, then ten in one frame from ten threads.
        const string game = """
            component Lane { uint index; }
            void Start() { SpawnLanes(); }
            [Threads(3)] void SpawnLanes(uint i) { cmd.Spawn(Lane(i)); }
            void Frame() { Beat(); Burst(); }
            void Beat(in Lane l) { if (frameIndex >= 5 && frameIndex < 65) playSound(Click, l.index == 0 ? 0.1 : l.index == 1 ? 0.01 : 0.001); }
            [Threads(10)] void Burst(uint i) { if (frameIndex == 70) playSound(Click, 0.1, 1, i % 2 == 0 ? -1 : 1); }
            """;
        int[] late = [0, 2, 3, 1, 3, 3, 0, 1, 2, 0, 3];
        (float[] left, float[] right) = Play(game, 100, missed ? f => f >= 90 ? 0 : late[f % late.Length] : null);
        double one = 100 * At(0.5f);
        double beats = 60 * (0.1 + 0.01 + 0.001);
        // A sound all the way to one side is louder there by the square root of 2, and silent on the other.
        Assert.That(left.Sum(s => (double)s) / one, Is.EqualTo(beats + 5 * 0.1 * Math.Sqrt(2)).Within(0.0004));
        Assert.That(right.Sum(s => (double)s) / one, Is.EqualTo(beats + 5 * 0.1 * Math.Sqrt(2)).Within(0.0004));
    }

    [TestCase(false), TestCase(true)]
    public void ASoundAtATimeOfTheSongIsThereToTheSample(bool missed)
    {
        const string game = """
            void Frame() { Ask(); }
            void Ask() {
                if (frameIndex == 2) { playMusic(Low, 0.4, -0.05); playSoundAt(0.25, Click, 1); playSoundAt(-0.02, Click, 1); }
                if (frameIndex == 20) playSoundAt(0.3, Click, 1);
                if (frameIndex == 50) { pauseMusic(); }
                if (frameIndex == 80) { resumeMusic(); playSoundAt(0.02, Click, 1); }
                if (frameIndex == 150) { playSoundAt(1, Click, 1); seekMusic(0.98); }
            }
            """;
        float[] left = Play(game, 200, missed ? f => f % 5 == 0 ? 0 : 3 : null).Left;
        List<int> clicks = [.. Enumerable.Range(1, left.Length - 1).Where(i => left[i] - left[i - 1] > 0.2f)];
        int song = Array.FindIndex(left, s => MathF.Abs(s - 0.1f) < 0.001f);
        Assert.That(clicks, Has.Count.EqualTo(3), $"{string.Join(" ", clicks)}, the song at {song}: what came too late, or before a seek, isn't heard");
        Assert.That(clicks[0] - song, Is.EqualTo(-960), "in the lead-in");
        int stood = left.Skip(song).Take(clicks[2] - song).Count(s => s == 0f);
        Assert.That(clicks[1] - song - (clicks[1] > song + 13000 ? stood : 0), Is.EqualTo(0.25 * Rate));
        Assert.That(clicks[2] - song - stood, Is.EqualTo(0.3 * Rate));
    }

    [Test]
    public void OneSongFadesIntoTheNext()
    {
        const string game = """
            void Frame() { Ask(); }
            void Ask() {
                if (frameIndex == 0) playMusic(Low, 0.8, 0);
                if (frameIndex == 40) playMusic(High, 0.6, 0, 0.25);
                if (frameIndex == 140) fadeMusic(0.2, 0.1);
                if (frameIndex == 200) stopMusic(0.05);
            }
            """;
        float[] left = Play(game, 230).Left;
        Assert.That(left[35 * FrameSamples], Is.EqualTo(0.2f).Within(1e-4f));
        int begins = Array.FindIndex(left, 35 * FrameSamples, s => MathF.Abs(s - 0.2f) > 1e-6f) - 1;
        for (int i = 0; i <= 12000; i += 100)
            Assert.That(left[begins + i], Is.EqualTo(0.2f * (1 - i / 12000f) + 0.3f * i / 12000f).Within(2e-4f), $"{i} samples in");
        Assert.That(left[180 * FrameSamples], Is.EqualTo(0.1f).Within(1e-4f), "after fadeMusic");
        Assert.That(left[^1], Is.Zero);
    }

    [Test]
    public void GroupsHaveTheirVolumeMuteAndFilterAndGiveWay()
    {
        const string game = """
            void Start() { cmd.Spawn(sources.Source(Low, group: FirstOwnGroup)); cmd.Spawn(sources.Source(High, group: MenuGroup, volume: 0.5)); Set(); }
            void Set() { setGroupVolume(FirstOwnGroup, 0.5); muteGroup(MenuGroup, true); }
            void Frame() { Ask(); }
            void Ask() {
                if (frameIndex == 30) muteGroup(MenuGroup, false);
                if (frameIndex == 60) { muteGroup(MenuGroup, true); lowerUnder(FirstOwnGroup, EffectsGroup, 0.1, 0.05); }
                if (frameIndex == 70) for (uint i = 0; i < 5; i++) playSound(Short, 0.0004);
                if (frameIndex == 72) playSound(Short, 0.01);
                if (frameIndex == 130) filterGroup(FirstOwnGroup, HighPass, 2000);
            }
            """;
        float[] left = Play(game, 170).Left;
        float own = 0.5f * At(0.25f);
        Assert.That(left[25 * FrameSamples], Is.EqualTo(own).Within(1e-5f), "the menus are muted");
        Assert.That(left[50 * FrameSamples], Is.EqualTo(own + 0.5f * At(0.5f)).Within(1e-5f));
        Assert.That(left[68 * FrameSamples], Is.EqualTo(own).Within(1e-5f));
        Assert.That(left[82 * FrameSamples], Is.EqualTo(0.1f * own).Within(1e-5f), "under an effect");
        Assert.That(left[125 * FrameSamples], Is.EqualTo(own).Within(1e-5f), "and up again");
        Assert.That(left[^1], Is.Zero.Within(1e-4f), "a level isn't above 2000 Hz");
    }

    [Test]
    public void ASourceIsHeardFromItsPlaceForAsLongAsItLives()
    {
        const string game = """
            tag Goes;
            singleton Marks { Entity thing; }
            void Start() { cmd.Spawn(sources.Ear, place.Position(float3(10, 0, 0))); SpawnThing(); }
            void SpawnThing() { Marks.thing = cmd.Spawn(Goes, sources.Source(Low, near: 10, far: 110, fadeOut: 0.05), place.Position(float3(70, 0, 0))); }
            void Frame() { Move(); End(); }
            void Move(ref place.Position p, Goes) { if (frameIndex == 40) p.position = float3(10, -5, 0); if (frameIndex == 80) p.position = float3(-200, 0, 0); if (frameIndex == 120) p.position = float3(10, 20, 0); }
            void End() { if (frameIndex == 160) cmd.Delete(Marks.thing); }
            """;
        (float[] left, float[] right) = Play(game, 200);
        // 60 away of 10 to 110: a quarter as loud, and to the right.
        double angle = (0.8 + 1) * Math.PI / 4;
        Assert.That(left[35 * FrameSamples], Is.EqualTo(0.25 * At(0.25f) * Math.Sqrt(2) * Math.Cos(angle)).Within(1e-5));
        Assert.That(right[35 * FrameSamples], Is.EqualTo(0.25 * At(0.25f) * Math.Sqrt(2) * Math.Sin(angle)).Within(1e-5));
        Assert.That(left[75 * FrameSamples], Is.EqualTo(At(0.25f)).Within(1e-5), "right above");
        Assert.That(left[110 * FrameSamples], Is.Zero, "out of hearing");
        Assert.That(left[150 * FrameSamples], Is.EqualTo(0.81 * At(0.25f)).Within(1e-5), "back");
        int end = Array.FindIndex(left, 155 * FrameSamples, s => s == 0f);
        int falls = Array.FindIndex(left, 155 * FrameSamples, s => s < 0.80f * At(0.25f));
        Assert.That(end - falls, Is.EqualTo(0.05 * Rate).Within(60), "it dies away in 0.05 s");
    }

    [Test]
    public void ASourceThatPlaysOnceIsSilentAfterItsEnd()
    {
        const string game = "void Start() { cmd.Spawn(sources.Source(Short, once: true)); }\nvoid Frame() { Nothing(); }\nvoid Nothing(in sources.Source s) { }";
        Assert.That(Play(game, 60).Left.Count(s => s != 0f), Is.EqualTo(240));
    }
}
