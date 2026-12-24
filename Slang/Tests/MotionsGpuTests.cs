using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Motions (<c>engine.anim</c>, Docs/xslang/frame-lists.md §7.5), a sixteenth of a second a frame, which floats hold exactly.</summary>
public sealed class MotionsGpuTests
{
    private const double Step = 1 / 16.0;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Game = """
        module game;
        using engine.anim as anim;
        singleton Probe { float root; float arm; float leg; uint marks; uint frame; uint moves; float at; }
        component Turn { float angle; uint face; }
        const uint Arm = 1, Leg = 2;
        event Hit { Entity who; }
        prefab Body { anim.Player; Turn; }
        prefab Limb { anim.Part; Turn; }

        void Start() { Make(); }
        void Make() {
            Entity body = cmd.Spawn(Body);
            Entity arm = cmd.SpawnChild(body, Limb, anim.Part(Arm));
            cmd.SpawnChild(arm, Limb, anim.Part(Leg));
        }
        void Frame() { Drive(); anim.Play(); Count(); LookRoot(); LookParts(); Probe.frame++; }
        void Count(Hit h) { Probe.marks++; }
        void LookRoot(in anim.Player p, in Turn t) { Probe.root = t.angle; Probe.moves = p.moves; Probe.at = anim.timeOf(p); }
        void LookParts(in anim.Part p, in Turn t) { if (p.name == Arm) Probe.arm = t.angle; else Probe.leg = t.angle; }

        """;

    private readonly record struct Seen(float Root, float Arm, float Leg, uint Marks, uint Moves, float Time);

    /// <summary>What the frames show with <paramref name="motions"/> and, in each frame <c>f</c> before they are played, <paramref name="drive"/>.</summary>
    private static List<Seen> Play(string motions, string drive, int frames, int often = 1, string before = "", string after = "")
    {
        var seen = new List<Seen>();
        FrameProbe.Play(SpineBackend.CompileFrames(Files(motions, drive, before, after)), world =>
        {
            for (int i = 0; i < frames; i++)
            {
                uint[] words = world.Run([i * Step / often], Step / often);
                float At(int k) => System.BitConverter.UInt32BitsToSingle(words[k]);
                seen.Add(new Seen(At(0), At(1), At(2), words[3], words[5], At(6)));
            }
        });
        return seen;
    }

    private static List<(string, string)> Files(string motions, string drive, string before = "", string after = "")
    {
        string game = Game.Replace("Probe.frame++;", "Next();").Replace("Drive(); anim.Play();", $"{before}Drive(); anim.Play(); {after}") + $"void Next() {{ Probe.frame++; }}\nvoid Drive(ref anim.Player p) {{ uint f = Probe.frame; {drive} }}\n{motions}\n";
        return SpineModules.ResolveImports([("game.xs", game)], Path.Combine(ShippedLibrary.Path, "..", "Spine"));
    }

    [Test]
    public void KeysAreWhereTheyAreWrittenAndALoopGoesRound()
    {
        List<Seen> seen = Play("motion Swing loop { Turn.angle { 0: 0; 0.25: 4; 0.5: 0; } Arm Turn.angle { 0: 1; 0.25: 3 : snap; } }", "if (f == 0) anim.play(p, Swing, 0);", 12);
        Assert.That(seen.Select(s => s.Root), Is.EqualTo(new float[] { 1, 2, 3, 4, 3, 2, 1, 0, 1, 2, 3, 4 }).Within(1e-4));
        Assert.That(seen.Select(s => s.Leg), Is.All.Zero, "no motion names the leg");
    }

    private const string Two = "motion Low loop { Turn.angle { 0: 0; } Arm Turn.angle { 0: 0; } } motion High loop { Turn.angle { 0: 8; } Arm Turn.angle { 0: 8; } }\n";

    [Test]
    public void AChangeOfMotionNeverJumpsAlsoInTheMiddleOfAnother()
    {
        List<Seen> seen = Play(Two, "if (f == 0) anim.play(p, Low, 0); if (f == 2) anim.go(p, High, 0.5); if (f == 6) anim.go(p, Low, 0.5);", 18);
        float[] at = [.. seen.Select(s => s.Root)];
        Assert.That(at[1], Is.Zero);
        Assert.That(at[5], Is.EqualTo(4).Within(1e-3), "half way after half its time");
        Assert.That(at.Zip(at.Skip(1), (a, b) => System.Math.Abs(b - a)).Max(), Is.LessThan(2), "no step of a change is a jump");
        Assert.That(at[6], Is.InRange(3.5f, 4f), "it turns back from where it was");
        Assert.That(at[13], Is.Zero.Within(1e-3), "and is there after the time it was given");
        Assert.That(seen.Select(s => s.Arm), Is.EqualTo(at).Within(1e-4), "parts blend as their player does");
    }

    [Test]
    public void ABlendIsTheSameAtEveryFrameRate()
    {
        const string drive = "if (time >= 0.25) anim.go(p, High, 0.5); else anim.go(p, Low, 0);";
        float[] slow = [.. Play(Two, drive, 12).Select(s => s.Root)];
        float[] often = [.. Play(Two, drive, 24, 2).Select(s => s.Root)];
        Assert.That(often.Where((_, i) => i % 2 == 1), Is.EqualTo(slow).Within(1e-3));
    }

    [Test]
    public void AMotionOnAHigherLayerTakesOnlyWhatItNamesAndLetsGoAtItsEnd()
    {
        const string motions = """
            motion Run loop { Arm Turn.angle { 0: 1; } Leg Turn.angle { 0: 0; 0.5: 8; 1: 0; } }
            motion Strike { Arm Turn.angle { 0: 5; 0.25: 9; } }
            """;
        List<Seen> seen = Play(motions, "if (f == 0) anim.play(p, Run, 0); if (f == 4) anim.play(p, Strike, 0, 1);", 14);
        Assert.That(seen.Take(4).Select(s => s.Arm), Is.All.EqualTo(1f));
        Assert.That(seen.Skip(4).Take(4).Select(s => s.Arm), Is.EqualTo(new float[] { 6, 7, 8, 9 }).Within(1e-4));
        Assert.That(seen.Skip(8).Select(s => s.Arm), Is.All.EqualTo(1f).Within(1e-4), "it let go");
        Assert.That(seen.Select(s => s.Leg), Is.EqualTo(new float[] { 1, 2, 3, 4, 5, 6, 7, 8, 7, 6, 5, 4, 3, 2 }).Within(1e-4), "the leg ran on");
        float[] soft = [.. Play(motions, "if (f == 0) anim.play(p, Run, 0); if (f == 4) anim.play(p, Strike, 0.25, 1);", 14).Select(s => s.Arm)];
        Assert.That(soft.Zip(soft.Skip(1), (a, b) => System.Math.Abs(b - a)).Max(), Is.LessThan(5), "in and out over the blend");
        Assert.That(soft[^1], Is.EqualTo(1).Within(1e-3));
        Assert.That(soft[8], Is.InRange(5f, 9f), "still on its way back a frame after the end");
    }

    [Test]
    public void AMarkIsPassedOnceARoundWhateverTheFramesAre()
    {
        const string motion = "motion Beat3 loop { Turn.angle { 0: 0; 0.5: 1; } at 0: cmd.Emit(Hit(self)); at 0.25: cmd.Emit(Hit(self)); }";
        // Marks at 0, 0.25, 0.5, … : by the end of frame n, (n + 1) / 16 s have passed.
        uint[] each = [.. Play(motion, "if (f == 0) anim.play(p, Beat3, 0);", 17).Select(s => s.Marks)];
        Assert.That(each, Is.EqualTo(Enumerable.Range(1, 17).Select(n => 1u + (uint)(n / 4))));
        uint[] fast = [.. Play(motion, "if (f == 0) anim.play(p, Beat3, 0, 0, 3);", 9).Select(s => s.Marks)];
        Assert.That(fast[^1], Is.EqualTo(1u + 6u), "a frame of 3/16 s steps over marks, and none is lost: 27/16 s have 0.25 in them six times");
    }

    [Test]
    public void AMotionThatEndsStaysAtItsEndAndCostsNothingMore()
    {
        const string motion = "motion Open { Turn.angle { 0: 0; 0.25: 4; } at 0.25 : cmd.Emit(Hit(self)); }";
        List<Seen> seen = Play(motion, "if (f == 0) anim.play(p, Open, 0); if (f == 8) anim.play(p, Open, 0, 0, -1);", 16);
        Assert.That(seen.Take(8).Select(s => s.Root), Is.EqualTo(new float[] { 1, 2, 3, 4, 4, 4, 4, 4 }).Within(1e-4));
        Assert.That(seen[7].Moves, Is.Zero);
        Assert.That(seen[7].Marks, Is.EqualTo(1u), "the mark on the very end, once");
        Assert.That(seen.Skip(8).Take(6).Select(s => s.Root), Is.EqualTo(new float[] { 3, 2, 1, 0, 0, 0 }).Within(1e-4), "backwards");
        Assert.That(seen[^1].Marks, Is.EqualTo(2u), "backwards it starts on the mark");
    }

    [Test]
    public void ASeekPassesNoMarks()
    {
        const string motion = "motion Long { Turn.angle { 0: 0; 2: 32; } at 0.5: cmd.Emit(Hit(self)); at 1.5: cmd.Emit(Hit(self)); }";
        List<Seen> seen = Play(motion, "if (f == 0) anim.play(p, Long, 0); if (f == 2) anim.seek(p, 1.25);", 8);
        Assert.That(seen.Select(s => s.Root), Is.EqualTo(new float[] { 1, 2, 21, 22, 23, 24, 25, 26 }).Within(1e-3));
        Assert.That(seen.Select(s => s.Marks), Is.EqualTo(new uint[] { 0, 0, 0, 0, 0, 1, 1, 1 }));
    }

    [Test]
    public void MotionsInBeatsAreWhereTheSongIsAlsoAfterASeek()
    {
        const string motions = """
            motion Nod loop beats 2 { Turn.angle { 0: 0; 1: 8; } at 1: cmd.Emit(Hit(self)); }
            motion Clap beats { Arm Turn.angle { 0: 0; 1: 8; } }
            """;
        // A quarter of a beat a frame, from beat 7; at frame 6 the song is put back to beat 4.5.
        const string play = "if (f == 0) anim.play(p, Nod, 0); if (f == 1) anim.play(p, Clap, 0, 1);";
        List<Seen> seen = Play(motions + "\nvoid Song() { uint f = Probe.frame; anim.Beat.now = f < 6 ? 7 + f * 0.25 : 4.5 + (f - 6) * 0.25; }", play, 12, 1, "Song(); ");
        // Beats 7, 7.25, …: the loop's own time is the beat less the last even one, and the way back takes the second beat.
        Assert.That(seen.Take(6).Select(s => s.Root), Is.EqualTo(new float[] { 8, 6, 4, 2, 0, 2 }).Within(1e-4));
        Assert.That(seen.Skip(6).Select(s => s.Root), Is.EqualTo(new float[] { 4, 6, 8, 6, 4, 2 }).Within(1e-4));
        Assert.That(seen.Take(6).Select(s => s.Arm), Is.EqualTo(new float[] { 0, 0, 2, 4, 6, 8 }).Within(1e-4), "one that isn't a loop starts on the beat it was played on");
        Assert.That(seen[5].Marks, Is.EqualTo(1u), "it started on the mark at beat 7");
        Assert.That(seen[7].Marks, Is.EqualTo(1u), "and the seek passed none");
        Assert.That(seen[8].Marks, Is.EqualTo(2u), "beat 5");
    }

    [Test]
    public void TwoMotionsMixAtTheSamePartOfTheirLengths()
    {
        const string motions = """
            motion Walk loop { Turn.angle { 0: 0; 0.5: 8; 1: 0; } }
            motion Dash loop { Turn.angle { 0: 0; 1: 16; 2: 0; } Arm Turn.angle { 0: 3; } }
            """;
        List<Seen> seen = Play(motions, "if (f == 0) { anim.play(p, Walk, 0); anim.setMix(p, Dash, 0.5); }", 8);
        Assert.That(seen.Select(s => s.Root), Is.EqualTo(Enumerable.Range(1, 8).Select(n => n * 1.5f)).Within(1e-3));
        Assert.That(seen[^1].Arm, Is.EqualTo(3f), "what only one names is that one's");
    }

    [Test]
    public void RotationsTakeTheShortWayAndEasingsAreFunctions()
    {
        const string motions = """
            component Pose { float4 rotation = float4(0, 0, 0, 1); }
            float4 about(float a) { return float4(0, 0, sin(a / 2), cos(a / 2)); }
            float lazy(float x) { return x / 2; }
            motion Spin { Turn.angle { 0: 0; 0.5: 8 : lazy; } Arm Turn.angle { 0: 0; 0.5: 8 : smooth; } Leg Pose.rotation { 0: about(0.2); 0.5: -about(-0.2); } }
            void Give(Entity e, in anim.Part p, !Pose) { if (p.name == Leg) cmd.Add(e, Pose()); }
            void Take(ref Turn t, in Pose p, in anim.Part) { t.angle = 2 * atan2(p.rotation.z * sign(p.rotation.w), abs(p.rotation.w)); }
            """;
        List<Seen> seen = Play(motions, "if (f == 2) anim.play(p, Spin, 0);", 12, 1, "Give(); ", "Take(); ");
        Assert.That(seen[5].Root, Is.EqualTo(2f).Within(1e-4), "half way of an easing that gives half");
        Assert.That(seen[5].Arm, Is.EqualTo(4f).Within(1e-4));
        Assert.That(seen[5].Leg, Is.Zero.Within(1e-3), "the short way from 0.2 to -0.2 goes through 0, not half way round");
        Assert.That(seen[^1].Leg, Is.EqualTo(-0.2f).Within(1e-3));
    }

    [Test]
    public void AProblemInAKeysValueIsOnItsOwnLine()
    {
        List<(string Label, string Text)> files = Files("motion Go {\n  Turn.angle {\n    0: 0;\n    1: nothing;\n  }\n}", "anim.go(p, Go);");
        int line = files.Find(f => f.Label == "game.xs").Text.Split("nothing")[0].Count(c => c == '\n') + 1;
        Assert.That(() => SpineBackend.CompileFrames(files), Throws.Exception.With.Message.Contains($"game.xs:{line}:"));
    }
}
