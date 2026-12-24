using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>What a list may ask of its thread, its world's tables and the game's time (Docs/xslang/frame-lists.md §7.1).</summary>
[TestFixture]
public sealed class StepWordsGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static uint[] Run(string source, double fps, double seconds)
    {
        uint[] seen = [];
        FrameProbe.Play(SpineBackend.CompileFrames([("words.xs", source)]), world => seen = world.Run(WorldRuns.Even(fps, seconds)));
        return seen;
    }

    [Test]
    public void AStepThatReservesRunsOnceThereIsRoomWithWhatItsBufferHeld()
    {
        uint[] seen = Run("""
            singleton Probe { uint missed; uint wrong; uint rows; uint steps; }
            pool Buffer table { type: uint, rows: 16 };
            void FixedStep() { Fit(); Fill(); Check(); }
            void Fit() { if (!table.reserve(16 << min(GameClock.step, 10))) return; if (++Probe.steps != GameClock.step) Probe.missed++; Probe.rows = table.rows; }
            [Threads(4096)] void Fill(uint i) { if (i / 16 == GameClock.step) table[i] = i + 5; }
            [Threads(4096)] void Check(uint i) { if (i >= 16 && i / 16 < GameClock.step && table[i] != i + 5) Probe.wrong++; }
            void Frame() { }
            """, 60, 0.25);
        Assert.That(seen[..2], Is.EqualTo(new uint[] { 0, 0 }), "every step ran once, and nothing written was lost");
        Assert.That(seen[2], Is.GreaterThanOrEqualTo(16u << 10));
        Assert.That(seen[3], Is.EqualTo(61), "a quarter of a second, with the step at 0");
    }

    [Test]
    public void EachThreadOfASystemHasANumberOfItsOwn()
    {
        uint[] seen = Run("""
            singleton Probe { uint count; uint sum; uint twice; uint past; uint owned; }
            component Number { uint n; }
            component Even { uint n; }
            relation Owns by key { uint key; }
            pool Buffer taken { type: uint, rows: 1024 };
            void Start() { Make(); }
            [Threads(300)] void Make(uint i) { Entity e = cmd.Spawn(Number(i)); if (i % 3 == 0) cmd.Add(e, Even(i)); if (i % 10 == 0) cmd.Add(e, Owns(i)); }
            void FixedStep() { Reset(); Take(); Look(); }
            void Reset() { Probe.count = 0; Probe.sum = 0; Probe.twice = 0; Probe.past = 0; Probe.owned = Count<Owns>(); for (uint i = 0; i < 300; i++) taken[i] = 0; }
            void Take(Entity e, in Number n) { uint was; InterlockedAdd(taken[threadIndex], 1, was); if (was != 0) Probe.twice++; Probe.count++; Probe.sum += threadIndex; if (e.id >= entityIds()) Probe.past++; }
            void Look() { }
            void Frame() { }
            """, 240, 0.05);
        Assert.That(seen, Is.EqualTo(new uint[] { 300, 299 * 300 / 2, 0, 0, 30 }));
    }

    [Test]
    public void GameTimeIsTheStepsInAStepAndBetweenTheLastTwoInAFrame()
    {
        uint[] seen = Run("""
            singleton Probe { uint stepOff; uint frameOff; uint frames; }
            void FixedStep() { InStep(); }
            void InStep() { if (gameTime != time) Probe.stepOff++; }
            void Frame() { InFrame(); }
            void InFrame()
            {
                Probe.frames++;
                float ahead = GameClock.time - gameTime;
                if (ahead < -0.00001 || ahead > GameClock.length + 0.00001 || abs(gameTime - time) > 0.0001) Probe.frameOff++;
            }
            """, 100, 0.5);
        Assert.That(seen[..3], Is.EqualTo(new uint[] { 0, 0, 50 }));
    }
}
