using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Tools.Shaders;

namespace Xanadu.Tests.Shaders;

/// <summary>
/// <c>-1 f</c> (<see cref="WorldRun.BackFrame"/>) steps back exactly one frame from the frame shown, on a live run and
/// after <c>-1 s</c> (<see cref="WorldRun.Back"/>) put the run elsewhere; re-armed frames run to their end as fast as
/// the host bursts them.
/// </summary>
[TestFixture]
public sealed class WorldRewindTests
{
    private const float LiveStep = 0.05f;

    [Test]
    public void OneFrameBackGoesBackOneFrameFromALiveRun()
    {
        var stage = new Stage();
        var run = new WorldRun(stage, () => { });
        for (int i = 0; i < 60; i++)
            HostFrame(run);
        Assert.That((stage.Frame, run.Tape.Position, run.Tape.Count), Is.EqualTo((60u, 60, 60)));
        Assert.That(stage.World.Counter, Is.EqualTo(60u));

        Assert.That(run.BackFrame(), Is.True);
        Settle(run);
        Assert.That(run.Paused, Is.True);
        Assert.That((stage.Frame, run.Tape.Position, run.Tape.Count), Is.EqualTo((59u, 59, 60)));
        Assert.That(stage.World.LastClock.Frame, Is.EqualTo(58u), "the frame shown is one before the held frame");
        Assert.That(run.Clock.Time, Is.EqualTo(run.Tape.TimeAt(58)));
        Assert.That(stage.World.Counter, Is.EqualTo(59u));

        Assert.That(run.BackFrame(), Is.True);
        Settle(run);
        Assert.That((stage.Frame, run.Tape.Position), Is.EqualTo((58u, 58)));
        Assert.That(stage.World.LastClock.Frame, Is.EqualTo(57u), "a second step goes back exactly one frame again");
        Assert.That(run.Clock.Time, Is.EqualTo(run.Tape.TimeAt(57)));
        Assert.That(stage.World.Counter, Is.EqualTo(58u));
    }

    [Test]
    public void RepeatedOneFrameBacksStepBackOneEachAfterBackASecond()
    {
        var stage = new Stage();
        var run = new WorldRun(stage, () => { });
        for (int i = 0; i < 60; i++)
            HostFrame(run);
        run.Pause();
        Settle(run);
        Assert.That((stage.Frame, run.Tape.Position), Is.EqualTo((61u, 61)));
        int target = run.Tape.At(run.Clock.Time - 1f);
        Assert.That(target, Is.LessThan(40), "-1 s reaches back about twenty live frames");

        Assert.That(run.Back(1f), Is.True);
        Settle(run);
        Assert.That((stage.Frame, run.Tape.Position), Is.EqualTo(((uint)target + 1, target + 1)));
        Assert.That(stage.World.LastClock.Frame, Is.EqualTo((uint)target));
        Assert.That(stage.World.Counter, Is.EqualTo((uint)target + 1));

        int position = run.Tape.Position;
        for (int step = 0; step < 3; step++)
        {
            Assert.That(run.BackFrame(), Is.True);
            Settle(run);
            position--;
            Assert.That((stage.Frame, run.Tape.Position), Is.EqualTo(((uint)position, position)), $"step {step}");
            Assert.That(stage.World.LastClock.Frame, Is.EqualTo((uint)(position - 1)), $"frame shown after step {step}");
            Assert.That(run.Clock.Time, Is.EqualTo(run.Tape.TimeAt(position - 1)), $"clock after step {step}");
            Assert.That(stage.World.Counter, Is.EqualTo((uint)position), $"world after step {step}");
        }
    }

    [Test]
    public void ThenPressQueuesEveryRepeatAsItsOwnCommand()
    {
        RunStripSystem.Then.Clear();
        try
        {
            RunStripSystem.ThenPress("backframe:3");
            Assert.That(RunStripSystem.Then.Select(each => each.Command), Is.EqualTo(new[]
            {
                ToolCommand.BackFrame, ToolCommand.BackFrame, ToolCommand.BackFrame,
            }), "each -1 f is pressed in turn, not once with steps after it");
            RunStripSystem.Then.Clear();
            RunStripSystem.ThenPress("back:2,step:3");
            Assert.That(RunStripSystem.Then.Select(each => each.Command), Is.EqualTo(new[]
            {
                ToolCommand.Rewind, ToolCommand.Rewind,
                ToolCommand.Step, ToolCommand.Step, ToolCommand.Step,
            }));
        }
        finally
        {
            RunStripSystem.Then.Clear();
        }
    }

    [Test]
    public void MirrorFollowsTheFrameSequenceAndSnapshots()
    {
        var stage = new Stage();
        var run = new WorldRun(stage, () => { });
        var mirror = new Mirror();
        run.Mirror = mirror;
        for (int i = 0; i < 5; i++)
            HostFrame(run);
        Assert.That(mirror.Indices, Is.EqualTo(new[] { 0u, 1u, 2u, 3u, 4u }));
        Assert.That(mirror.Times[^1], Is.EqualTo(stage.World.LastClock.Time));
        Assert.That(run.Tape.FrameAt(0), Is.Not.Null);
        Assert.That(run.Tape.FrameAt(999), Is.Null);

        run.Pause();
        Settle(run);
        Assert.That(mirror.Snapshots, Does.Contain(-1));
        Assert.That(mirror.Indices[^1], Is.EqualTo(5u));

        run.Again();
        HostFrame(run);
        Assert.That(mirror.Restores, Does.Contain(-1));
        Assert.That(mirror.Indices[^1], Is.EqualTo(5u), "the held frame runs again at the same index");
        Assert.That(stage.Frame, Is.EqualTo(6u));
    }

    /// <summary>A mirror that only remembers what it was asked to run and keep.</summary>
    private sealed class Mirror : IWorldMirror
    {
        public bool Available => true;
        public List<uint> Indices { get; } = [];
        public List<float> Times { get; } = [];
        public List<int> Snapshots { get; } = [];
        public List<int> Restores { get; } = [];

        public void Snapshot(int slot, bool spill = false, bool now = false) => Snapshots.Add(slot);
        public void Forget(int slot) { }
        public void Restore(int slot) => Restores.Add(slot);
        public SpineSnapshotInfo? SnapshotInfo(int slot) => null;
        public void Tune(IEnumerable<SpineTune> tunes) { }
        public void Reset() { }

        public void Sync(CommandBuffer commands, uint frameIndex, Func<int, SpineFrame?> frameAt, SpineFrame frame, DebugStepCut? cut)
        {
            Indices.Add(frameIndex);
            Times.Add(frame.Time);
        }
    }

    [Test]
    public void AWorldTooBigForTheRingGoesBackByReplay()
    {
        var stage = new Stage();
        stage.World.SnapshotBytes = FrameRing.MostWorldBytes + 1;
        var run = new WorldRun(stage, () => { });
        for (int i = 0; i < FrameRing.Every * 2; i++)
            HostFrame(run);
        Assert.That((run.Ring.Count, run.Ring.TooBig), Is.EqualTo((0, true)), "no copy of it is taken");

        uint before = stage.Frame;
        Assert.That(run.BackFrame(), Is.True);
        Settle(run);
        Assert.That(stage.Frame, Is.EqualTo(before - 1));
        Assert.That(stage.World.Counter, Is.EqualTo(before - 1), "the tape ran again from RESET");
    }

    [Test]
    public void AHeavyWorldRunsFewerFramesOnAClockThatKeepsUp()
    {
        const float host = 1f / 240;
        var stage = new Stage();
        var run = new WorldRun(stage, () => { });
        for (int i = 0; i < 3; i++)
            run.Pace.Took(20);
        for (int i = 0; i < 480; i++)
        {
            run.Tick(host);
            run.Render(null!);
        }
        Assert.That(run.Pace.Held, Is.True);
        Assert.That(stage.Frame, Is.EqualTo(2000 / run.Pace.PeriodMs).Within(3));
        Assert.That(run.Clock.Time, Is.EqualTo(2f).Within(0.1f), "held back, it doesn't slow down");
    }

    /// <summary>One host frame as the tool runs it: tick the run, render its due frame, then draw the host's bursts.</summary>
    private static void HostFrame(WorldRun run)
    {
        run.Tick(LiveStep);
        run.Render(null!);
        while (run.Burst())
            run.Render(null!);
    }

    /// <summary>Host frames until the frames the run asked for have all run (a burst finishes them without waiting host frames).</summary>
    private static void Settle(WorldRun run)
    {
        for (int guard = 0; run.Busy && guard < 1000; guard++)
            HostFrame(run);
        Assert.That(run.Busy, Is.False, "the frames asked for never finished");
    }

    /// <summary>A stage whose world counts the frames it ran and keeps snapshots as that count.</summary>
    private sealed class Stage : IRunStage
    {
        private uint _frame;

        public TestWorld World { get; } = new();
        public bool Active => true;
        public string? Fault => null;
        ISpineWorld? IRunStage.World => World;
        public SpineSounds Sounds { get; } = new();

        public uint Frame
        {
            get => _frame;
            set => _frame = value;
        }

        public SpineFrame LiveFrame(float time, float dt) =>
            new(new SpineInputFrame([], default, [], [], default, []), time, dt, 0f, [], []);

        public void Tune(IEnumerable<SpineTune> tunes) { }
        public void PutMusic(SpineMusicRow music) { }
        public string? Show(SpinePlan plan, bool keep = true) => null;

        public void Restart()
        {
            _frame = 0;
            World.Reset();
        }

        public void Run(CommandBuffer commands, SpineFrame given, DebugStepCut? cut = null)
        {
            World.RunFrame(new SpineClock(_frame, given.Time, given.Dt, given.Beat));
            _frame++;
        }
    }

    /// <summary>A world whose state is its frame count; snapshots keep that count and the clock of the last frame run.</summary>
    private sealed class TestWorld : ISpineWorld
    {
        private readonly Dictionary<int, (uint Counter, SpineClock Clock)> _slots = [];
        private (uint Counter, SpineClock Clock)? _pending;

        public uint Counter { get; private set; }
        public SpineClock LastClock { get; private set; }
        public bool Settled => true;
        public bool SeeThrough { get; set; }
        public string? RestoreNote => null;
        public bool Active => true;

        public void Reset()
        {
            (Counter, LastClock, _pending) = (0u, default, null);
        }

        public void RunFrame(SpineClock clock)
        {
            if (_pending is { } restore)
                (Counter, LastClock) = restore;
            _pending = null;
            Counter++;
            LastClock = clock;
        }

        public void Snapshot(int slot, bool spill = false, bool now = false) => _slots[slot] = (Counter, LastClock);

        public void Spill(int slot) { }
        public long SnapshotBytes { get; set; } = 1;

        public SpineSnapshotInfo? SnapshotInfo(int slot) =>
            _slots.TryGetValue(slot, out (uint Counter, SpineClock Clock) kept)
                ? new SpineSnapshotInfo(true, false, 1, 1, kept.Clock)
                : null;

        public bool HasSnapshot(int slot) => _slots.ContainsKey(slot);

        public void Forget(int slot) => _slots.Remove(slot);

        public bool Restore(int slot)
        {
            if (!_slots.TryGetValue(slot, out (uint Counter, SpineClock Clock) kept))
                return false;
            _pending = kept;
            return true;
        }

        public IGpuBridge Bridge => throw new NotSupportedException();
        public int Loads => 0;
        public SpineWorldView? World => null;
        public SpineWorldGauges? Gauges => null;
        public SpineWorldInspection? Inspection => null;
        public SpineFontStrip? Font { get; set; }
        public string? Kept => null;
        public void Inspect(bool active, int selectedArchetype = -1) { }
        public uint Sampled(Texture texture, bool layers = false) => 0u;
        public SpineValue Value(string component) => throw new NotSupportedException();
        public void Add(int entity, string kind, ReadOnlySpan<byte> bytes) => throw new NotSupportedException();
        public void ReserveSceneScratch(int words) { }
        public void Add(int entity, SpineValue value) => throw new NotSupportedException();
        public void Remove(int entity, string kind) { }
        public int SaveBuffers() => 0;
        public IReadOnlyList<SpineBufferSave> TakeBufferSaves() => [];
        public void Load(SpinePlan plan, bool keep = false) => throw new NotSupportedException();
        public bool ExportSnapshot(int slot, out SpineBackup? backup) { backup = null; return false; }
        public bool ImportSnapshot(int slot, SpineBackup backup) => false;
        public void RunFrame(CommandBuffer cmd, Texture target, long run, long finishedRun, SpineClock clock, DebugStepCut? cut = null, bool over = false) =>
            RunFrame(clock);
        public void Listen(long finishedRun) { }
        public void Retire(IDisposable? resource) { }
        public void Dispose() { }
    }
}
