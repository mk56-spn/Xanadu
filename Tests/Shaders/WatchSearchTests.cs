using System;
using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;
using Xanadu.Slang.Tests;
using Xanadu.Spine;

namespace Xanadu.Tests.Shaders;

/// <summary>
/// FIND, BREAK WHEN and HISTORY (<see cref="WatchSearch"/>) on a real world of the GPU: the run ends held at the frame and
/// the step that made the condition true, or back where it was with the reason.
/// </summary>
[TestFixture]
public sealed class WatchSearchTests
{
    // Play.combo counts up each frame, and Break puts it back to 0 on every fiftieth, handling one Missed. The Note entity is made
    // on the 20th frame, scores a point on the 60th and is deleted on the 90th.
    private const string Source = """
        singleton Play { uint n; int combo; float2 place; Entity note; }
        event Missed { uint lane; }
        outbox uint noteAt[2];
        component Score { float points; }
        void Start() { }
        void Frame() { Count(); Miss(); Break(); Life(); Earn(); Tell(); }
        void Count() { Play.n++; Play.combo += dt > 0.5 ? 2 : 1; }
        void Miss() { if (Play.n % 50u == 0u) cmd.Emit(Missed(Play.n)); }
        void Break(Missed m) { Play.combo = 0; }
        void Life()
        {
            if (Play.n == 20u) { Entity e = cmd.Spawn(Score(1.5)); Play.note = e; }
            if (Play.n == 90u) cmd.Delete(Play.note);
        }
        void Earn(ref Score s) { if (Play.n == 60u) s.points += 0.25; }
        void Tell() { noteAt[0] = Play.note.id; noteAt[1] = Play.note.gen; }
        """;

    private static readonly OutboxId<uint> NoteAt = new("noteAt");
    private static readonly Lazy<SpinePlan> Plan = new(() =>
    {
        SpineBackend.LibraryPath = ShippedLibrary.Path;
        return SpineBackend.CompileFrames([("watch.xs", Source)], watch: true);
    });

    private static WatchCondition Condition(string text, (uint, uint)? picked = null) =>
        WatchCondition.Of(Plan.Value, text, picked) is ({ } condition, _) ? condition : throw new AssertionException(WatchCondition.Of(Plan.Value, text, picked).Problem!);

    private static WatchedValue Value(string path, (uint, uint)? picked = null) =>
        WatchedValue.Of(Plan.Value, path, picked) is ({ } value, _) ? value : throw new AssertionException(WatchedValue.Of(Plan.Value, path, picked).Problem!);

    [Test]
    public void FindGoesToTheFrameAndStepBothWays() => On(620, bench =>
    {
        (WorldRun run, WatchSearch search) = (bench.Run, bench.Search);
        search.Find(Condition("Play.combo == 0"), back: true);
        bench.Settle();
        Assert.That((search.Message.Good, bench.Step, run.Tape.Position), Is.EqualTo((true, "Break", 600)), search.Message.Text);
        Assert.That(search.Message.Text, Does.Contain("50 -> 0").And.Contain("frame 600").And.Contain("handling Missed (lane 600)"));

        search.Find(Condition("Play.combo == 0"), back: true);
        bench.Settle();
        Assert.That((bench.Step, run.Tape.Position), Is.EqualTo(("Break", 550)), "the one before it, not the same again");

        search.Find(Condition("Play.combo == 0"), back: false);
        bench.Settle();
        Assert.That((search.Message.Good, bench.Step, run.Tape.Position), Is.EqualTo((true, "Break", 600)), search.Message.Text);

        search.Find(Condition("Play.combo >= 30"), back: true);
        bench.Settle();
        Assert.That((bench.Step, run.Tape.Position), Is.EqualTo(("Count", 580)));
        Assert.That(run.Tape.Count, Is.EqualTo(bench.Frames), "the tape is as it was");
    });

    [Test]
    public void AConditionNotFoundSaysWhyAndLeavesTheRunWhereItWas() => On(600, bench =>
    {
        (WorldRun run, WatchSearch search) = (bench.Run, bench.Search);
        search.Find(Condition("Play.combo > 99"), back: true);
        bench.Settle();
        Assert.That(search.Message, Is.EqualTo(("Play.combo > 99 never became true before this, back to frame 1, the run's start", false)));
        Assert.That((run.Tape.Position, run.Cut), Is.EqualTo((bench.Frames, (int?)null)));

        run.Seek(run.Tape.TimeAt(100));
        bench.Settle();
        search.Find(Condition("Play.combo >= 0"), back: false);
        bench.Settle();
        Assert.That(search.Message.Good, Is.False);
        Assert.That(search.Message.Text, Does.Contain("it is true here already"));
        Assert.That(run.Tape.Position, Is.EqualTo(101));

        search.Find(Condition("Play.combo > 99"), back: false);
        for (int i = 0; i < 100 && search.Progress?.StartsWith("searching", StringComparison.Ordinal) != true; i++)
            bench.HostFrame();
        Assert.That(search.Progress, Does.StartWith("searching frame"));
        search.Cancel();
        bench.Settle();
        Assert.That((search.Message.Text, run.Tape.Position), Is.EqualTo(("stopped", 101)));
    });

    [Test]
    public void BreakWhenPausesTheLiveRunAtTheStep() => On(110, bench =>
    {
        (WorldRun run, WatchSearch search) = (bench.Run, bench.Search);
        search.Arm(Condition("Play.combo == 0"));
        for (int i = 0; i < 200 && !run.Paused; i++)
            bench.HostFrame();
        bench.Settle();
        Assert.That((run.Paused, search.Message.Good, bench.Step, run.Tape.Position), Is.EqualTo((true, true, "Break", 150)), search.Message.Text);

        run.Play();
        for (int i = 0; i < 200 && !run.Paused; i++)
            bench.HostFrame();
        bench.Settle();
        Assert.That((bench.Step, run.Tape.Position), Is.EqualTo(("Break", 200)), "PLAY goes on to the next time, not the same one");
    });

    [Test]
    public void HistoryListsEveryChangeAndGoesToOne() => On(420, bench =>
    {
        (WorldRun run, WatchSearch search) = (bench.Run, bench.Search);
        (uint, uint) note = bench.Note;
        search.ListChanges(Value("Score.points", note));
        bench.Settle();
        WatchHistory list = search.History!;
        Assert.That(list.Rows.Select(r => (r.At.Frame + 1, WatchWords.Change(list.Value.Target, r))), Is.EqualTo(new[]
        {
            (90, "1.75 -> entity deleted"), (60, "1.5 -> 1.75"), (20, "entity made with 1.5"),
        }), "newest first, through the entity's whole life");
        Assert.That((list.Reach, list.More, list.Differs), Is.EqualTo(((int?)0, false, (string?)null)));
        Assert.That(run.Tape.Position, Is.EqualTo(bench.Frames), "back where it was");

        search.GoTo(1);
        bench.Settle();
        Assert.That((search.Message.Good, bench.Step, run.Tape.Position), Is.EqualTo((true, "Earn", 60)), search.Message.Text);
    });

    [Test]
    public void ALongHistoryIsReadAPageAtATime() => On(300, bench =>
    {
        WatchSearch search = bench.Search;
        search.ListChanges(Value("Play.n"));
        bench.Settle();
        var seen = new List<int>();
        for (int page = 0; page < 9; page++)
        {
            WatchHistory list = search.History!;
            seen.AddRange(list.Rows.Select(r => r.At.Frame));
            if (!list.More)
                break;
            search.ListOlder();
            bench.Settle();
        }
        Assert.That(seen, Is.EqualTo(Enumerable.Range(0, bench.Frames).Reverse()), "each frame's change once, none left out between pages");
    });

    [Test]
    public void ARerunThatDoesNotRepeatTheChangeSaysSo() => On(420, bench =>
    {
        WatchSearch search = bench.Search;
        search.ListChanges(Value("Play.combo"));
        bench.Settle();
        bench.Skew = true;
        search.GoTo(3);
        bench.Settle();
        Assert.That(search.Message.Good, Is.False);
        Assert.That(search.Message.Text, Does.Contain("this rerun didn't repeat it"));

        bench.Skew = false;
        search.ListChanges(Value("Play.combo"));
        bench.Settle();
        Assert.That(search.History!.Differs, Is.Not.Null, "the list says it came from a rerun that differs");
    });

    [TestCase("Play.combos == 0", "Play has no field combos. Its fields: combo, n")]
    [TestCase("Pley.combo == 0", "nothing is named Pley. Singletons: Play")]
    [TestCase("Play.combo = 0", "= sets a value; compare with ==")]
    [TestCase("Play.combo", "Play.combo compares nothing: write a condition, as Play.combo == 0")]
    [TestCase("Play.combo == 1.5", "Play.combo is a whole number; 1.5 isn't one")]
    [TestCase("Play.n == -1", "Play.n holds 0 to 4294967295, never -1")]
    [TestCase("Play.place == 1", "Play.place is 2 numbers: compare one of them, as Play.place.x")]
    [TestCase("Play.place.z == 1", "Play.place has 2 numbers, so no .z")]
    [TestCase("Score.points > 1", "Score is a component: pick an entity that has it in INSPECT first")]
    public void AWrongConditionSaysWhatIsWrong(string text, string problem)
    {
        (WatchCondition? condition, string? said) = WatchCondition.Of(Plan.Value, text, null);
        Assert.That(condition, Is.Null);
        Assert.That(said, Does.StartWith(problem));
    }

    private static void On(int frames, Action<Bench> test) => GpuSpine.Require().Run(Plan.Value, device =>
    {
        using var bench = new Bench(device);
        for (int i = 0; i < frames; i++)
            bench.HostFrame();
        test(bench);
        return 0;
    });

    /// <summary>A run of the plan with its search, driven a host frame at a time as the preview drives it.</summary>
    private sealed class Bench : IRunStage, IDisposable
    {
        private const float StepSeconds = 1f / 240;
        private readonly GraphicsDevice _device;
        private readonly Texture _target;
        private readonly ISpineWorld _world;
        private long _ran;

        public Bench(GraphicsDevice device)
        {
            _device = device;
            _target = Texture.Create2D(device, "spine:watch-search-target", 16, 16, TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            _world = SpineWorlds.Create(device);
            _world.Load(Plan.Value);
            _world.Bridge.ReadOutbox(NoteAt);
            Run = new WorldRun(this, _ => Search!.Send(_world.Bridge, Plan.Value, _ran));
            Search = new WatchSearch(Run, this);
        }

        public WorldRun Run { get; }
        public WatchSearch Search { get; }
        public int Frames => Run.Tape.Count;

        /// <summary>Whether frames now run on another clock, so that a rerun isn't the run.</summary>
        public bool Skew { get; set; }

        /// <summary>The system the held frame is cut after.</summary>
        public string Step => Run.Cut is { } cut ? Plan.Value.Doll1Steps[cut].Label.Split('/')[^1] : "";

        /// <summary>The Note entity's id and revision.</summary>
        public (uint, uint) Note => _world.Bridge.ReadOutbox(NoteAt) is [var id, var revision, ..] ? (id, revision) : default;

        public bool Active => true;
        public string? Fault => null;
        ISpineWorld? IRunStage.World => _world;
        public uint Frame { get; set; }
        public SpineSounds Sounds { get; } = new();

        /// <summary>One host frame as the tool runs it: hear the search, tick the run, render its due frames.</summary>
        public void HostFrame()
        {
            Search.Tick(_world.Bridge, Plan.Value);
            Run.Tick(StepSeconds);
            Run.Render(null!);
            while (Run.Burst())
                Run.Render(null!);
        }

        public void Settle()
        {
            for (int guard = 0; (Run.Busy || Search.Busy) && guard < 3000; guard++)
                HostFrame();
            Assert.That(Run.Busy || Search.Busy, Is.False, $"never finished: {Search.Progress}");
        }

        public SpineFrame LiveFrame(float time, float dt) => new(new SpineInputFrame([], default, [], [], [], default, []), time, dt, 0f, [], []);
        public void Tune(IEnumerable<SpineTune> tunes) { }
        public void PutMusic(SpineMusicRow music) { }
        public string? Show(SpinePlan plan, bool keep = true) => null;

        public void Restart()
        {
            Frame = 0;
            _world.Load(Plan.Value);
        }

        void IRunStage.Run(CommandBuffer commands, SpineFrame given, DebugStepCut? cut)
        {
            CommandBuffer own = _device.AcquireCommandBuffer();
            _world.RunFrame(own, _target, _ran, _ran - 1, new SpineClock(Frame, given.Time, Skew ? 1f : given.Dt, 0f), cut);
            _device.WaitForFence(_device.SubmitAndAcquireFence(own));
            _world.Listen(_ran++);
            Frame++;
        }

        public void Dispose()
        {
            _world.Dispose();
            _target.Dispose();
        }
    }
}
