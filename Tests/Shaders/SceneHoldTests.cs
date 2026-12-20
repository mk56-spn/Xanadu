using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang;
using SceneFiles = Xanadu.Slang.Scenes;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Tests.Shaders;

/// <summary>
/// Scene operations across the run's held frames, EDIT/PLAY/STOP and snapshot restores (Docs/xslang/spine.md §9.4i):
/// a paused world commits the frames a load applies so its batches accumulate; STOP restores the snapshot taken at PLAY
/// (which includes a load that was part of the edit); and restoring cancels an operation in flight and reports it.
/// </summary>
[TestFixture]
public sealed class SceneHoldTests
{
    [Test]
    public void HeldLoadCommitsItsBatches()
    {
        var stage = new Stage();
        var run = new WorldRun(stage, () => { });
        for (int i = 0; i < 3; i++) HostFrame(run);
        run.Pause();
        HostFrame(run);
        Assert.That(stage.World.Batches, Is.EqualTo(0));

        stage.World.Pending = 3;
        for (int i = 0; i < 3; i++)
        {
            run.Again();
            HostFrame(run);
        }
        Assert.That(stage.World.Pending, Is.EqualTo(0));
        Assert.That(stage.World.Batches, Is.EqualTo(3), "each applied batch stayed committed while the world was held");

        run.Again();
        HostFrame(run);
        Assert.That(stage.World.Batches, Is.EqualTo(3), "a later held frame runs on the committed world");
    }

    [Test]
    public void StopRestoresThePlaySnapshotAndCancelsTheSceneOp()
    {
        var stage = new Stage();
        var run = new WorldRun(stage, () => { });
        for (int i = 0; i < 2; i++) HostFrame(run);
        run.EditMode();
        HostFrame(run);
        stage.World.Pending = 2; // a load that is part of the edit
        for (int i = 0; i < 2; i++)
        {
            run.Again();
            HostFrame(run);
        }
        Assert.That(stage.World.Batches, Is.EqualTo(2));

        run.PlayMode();
        stage.World.Pending = 1; // a run-time change after PLAY is not part of the edited scene
        HostFrame(run);
        Assert.That(stage.World.Batches, Is.EqualTo(3));

        Assert.That(run.StopMode(), Is.True);
        for (int i = 0; i < 3; i++) HostFrame(run);
        Assert.That(stage.Restored, Is.EqualTo(1), "STOP told the stage the world was restored");
        Assert.That(stage.World.Batches, Is.EqualTo(2), "STOP put back the edited scene with the load that was part of it");
        Assert.That(run.Paused, Is.True);
        Assert.That(run.Editing, Is.True);
    }

    [Test]
    public void RestoringCancelsTheActiveLoadAndReportsIt()
    {
        var plan = new SpinePlan(0, 0, 256, 0, null!, [], [], [], [], [], [], [], [], 0, [], [], [], null!, null!, null!)
        {
            Saved = new SpineSavedLayout([], [], [], new SpineSavedKind("SceneId", 0, [])),
        };
        var store = new SceneStore();
        ISceneStore? previous = SceneFiles.Store;
        SceneFiles.Use(store);
        try
        {
            store.Bytes = SceneBinary.Write(new SceneDocument(1u, []));
            var world = new BridgeWorld();
            var session = new SceneHostSession();
            session.Use(plan);
            session.LoadMainScene(plan, "test/scene");
            session.Frame(plan, world);
            Assert.That(session.Busy, Is.True);
            Assert.That(session.Applying, Is.True, "the whole short file was sent, so the load is applying");

            session.Restored();
            Assert.That(session.Applying, Is.False);
            Assert.That(session.Busy, Is.True, "the scene state still has to be cleared on the GPU");
            SceneNotice notice = session.TakeNotices().Single();
            Assert.That(notice.Ok, Is.False);
            Assert.That(notice.Message, Does.Contain("not loaded").And.Contain("world was restored"));

            session.Frame(plan, world);
            Assert.That(session.Busy, Is.False);
            StagedInbox inbox = world.Channel.TakeStagedInboxes().Single(i => i.Name == SpineScene.Inbox);
            Assert.That(BitConverter.ToUInt32(inbox.Bytes.Span[..4]), Is.EqualTo(0u));
            Assert.That(BitConverter.ToUInt32(inbox.Bytes.Span.Slice(4, 4)), Is.EqualTo(SpineScene.OpReset));
            Assert.That(store.Bytes, Is.Not.Null, "the cancelled load changed no file");
        }
        finally
        {
            SceneFiles.Use(previous);
        }
    }


    [Test]
    public void SaveWritesTheSceneNameAndReportsTheFile()
    {
        var store = new SceneStore();
        ISceneStore? previous = SceneFiles.Store;
        SceneFiles.Use(store);
        try
        {
            uint[] words = SceneBinary.ToWords(SceneBinary.Write(new SceneDocument(1u, [])));
            uint[] outbox = new uint[SpineScene.ResponseHeaderWords + words.Length];
            words.CopyTo(outbox, SpineScene.ResponseHeaderWords);
            var response = new SpineScene.Response(9u, SpineScene.StatusOk, 1u, (uint)words.Length, 0u, (uint)words.Length, 0u, 0u);
            var messages = new List<(bool Ok, bool Warning, string Message)>();
            var writer = new SceneSaveWriter();
            writer.Begin(64);
            bool done = writer.Handle(response, outbox, "test/scene", (ok, warning, message) => messages.Add((ok, warning, message)), out _);
            Assert.That(done, Is.True);
            Assert.That(store.WrittenAs, Is.EqualTo("test/scene"), "Storage adds the .xscene extension");
            Assert.That(messages.Single().Ok, Is.True);
            Assert.That(messages.Single().Message, Does.Contain("test/scene.xscene"));
        }
        finally
        {
            SceneFiles.Use(previous);
        }
    }

    private static void HostFrame(WorldRun run)
    {
        run.Tick(0.05f);
        run.Render(null!);
        while (run.Burst())
            run.Render(null!);
    }

    private sealed class Stage : IRunStage
    {
        private uint _frame;
        public TestWorld World { get; } = new();
        public int Restored { get; private set; }
        public bool Active => true;
        public string? Fault => null;
        ISpineWorld? IRunStage.World => World;
        public SpineSounds Sounds { get; } = new();
        public bool SceneApplying => World.Applying;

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
        public void SceneRestored() => Restored++;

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

    /// <summary>A world whose committed batches are its scene state and whose pending batches live outside snapshots.</summary>
    private sealed class TestWorld : ISpineWorld
    {
        private readonly Dictionary<int, (uint Counter, int Batches, SpineClock Clock)> _slots = [];
        private (uint Counter, int Batches, SpineClock Clock)? _restore;

        public int Batches { get; private set; }
        public int Pending { get; set; }
        public bool Applying => Pending > 0;
        public uint Counter { get; private set; }
        public bool Settled => _restore is null;
        public bool SeeThrough { get; set; }
        public bool Active => true;
        public string? RestoreNote => null;
        public IGpuBridge Bridge => throw new NotSupportedException();
        public int Loads => 0;
        public string? Problem => null;
        public SpineWorldView? World => null;
        public SpineWorldGauges? Gauges => null;
        public SpineWorldInspection? Inspection => null;
        public SpineFontStrip? Font { get; set; }
        public string? Kept => null;

        public void Reset()
        {
            Batches = Pending = 0;
            _slots.Clear();
            _restore = null;
        }

        public void RunFrame(SpineClock clock)
        {
            if (_restore is { } kept)
            {
                (Counter, Batches) = (kept.Counter, kept.Batches);
                _restore = null;
            }
            if (Pending > 0)
            {
                Pending--;
                Batches++;
            }
            Counter++;
        }

        public void Snapshot(int slot, bool spill = false, bool now = false) => _slots[slot] = (Counter, Batches, default);

        public bool Restore(int slot)
        {
            if (!_slots.TryGetValue(slot, out (uint Counter, int Batches, SpineClock Clock) kept))
                return false;
            _restore = kept;
            return true;
        }

        public void Forget(int slot) => _slots.Remove(slot);
        public bool HasSnapshot(int slot) => _slots.ContainsKey(slot);
        public SpineSnapshotInfo? SnapshotInfo(int slot) => null;
        public void Spill(int slot) { }
        public void Inspect(bool active, int selectedArchetype = -1) { }
        public uint Sampled(Texture texture, bool layers = false) => 0u;
        public void Boot(string spineRoot) => throw new NotSupportedException();
        public SpineValue Value(string component) => throw new NotSupportedException();
        public void Add(int entity, string kind, ReadOnlySpan<byte> bytes) => throw new NotSupportedException();
        public void Add(int entity, SpineValue value) => throw new NotSupportedException();
        public string? LookOf(string module) => null;
        public bool IsTag(string kind) => false;
        public void ReserveSceneScratch(int words) { }
        public void SendRows(string inbox, ReadOnlySpan<byte> rows) { }
        public void Remove(int entity, string kind) { }
        public int SaveBuffers() => 0;
        public IReadOnlyList<SpineBufferSave> TakeBufferSaves() => [];
        public void Load(SpinePlan plan, bool keep = false) => throw new NotSupportedException();
        public bool ExportSnapshot(int slot, out SpineBackup? backup) { backup = null; return false; }
        public bool ImportSnapshot(int slot, SpineBackup backup) => false;
        public SpinePlan LoadSources(IEnumerable<(string Label, string Text)> files, params string[] moduleDirs) => throw new NotSupportedException();
        public void RunFrame(CommandBuffer cmd, Texture target, long run, long finishedRun, SpineClock clock, DebugStepCut? cut = null, bool over = false) =>
            RunFrame(clock);
        public void Listen(long finishedRun) { }
        public void Retire(IDisposable? resource) { }
        public void Dispose() { }
    }

    /// <summary>A world with a real bridge for SceneHostSession's inbox and outbox.</summary>
    private sealed class BridgeWorld : ISpineWorld
    {
        public GpuBridgeChannel Channel { get; } = new();
        public IGpuBridge Bridge => Channel;
        public bool Active => true;
        public int Loads => 0;
        public string? Problem => null;
        public SpineWorldView? World => null;
        public SpineWorldGauges? Gauges => null;
        public SpineWorldInspection? Inspection => null;
        public SpineFontStrip? Font { get; set; }
        public string? Kept => null;
        public bool Settled => true;
        public bool SeeThrough { get; set; }
        public string? RestoreNote => null;
        public void Inspect(bool active, int selectedArchetype = -1) { }
        public uint Sampled(Texture texture, bool layers = false) => 0u;
        public void Boot(string spineRoot) => throw new NotSupportedException();
        public SpineValue Value(string component) => throw new NotSupportedException();
        public void Add(int entity, string kind, ReadOnlySpan<byte> bytes) => throw new NotSupportedException();
        public void Add(int entity, SpineValue value) => throw new NotSupportedException();
        public string? LookOf(string module) => null;
        public bool IsTag(string kind) => false;
        public void ReserveSceneScratch(int words) { }
        public void SendRows(string inbox, ReadOnlySpan<byte> rows) { }
        public void Remove(int entity, string kind) { }
        public int SaveBuffers() => 0;
        public IReadOnlyList<SpineBufferSave> TakeBufferSaves() => [];
        public void Load(SpinePlan plan, bool keep = false) => throw new NotSupportedException();
        public void Snapshot(int slot, bool spill = false, bool now = false) { }
        public void Spill(int slot) { }
        public SpineSnapshotInfo? SnapshotInfo(int slot) => null;
        public bool ExportSnapshot(int slot, out SpineBackup? backup) { backup = null; return false; }
        public bool ImportSnapshot(int slot, SpineBackup backup) => false;
        public void Forget(int slot) { }
        public bool HasSnapshot(int slot) => false;
        public bool Restore(int slot) => false;
        public SpinePlan LoadSources(IEnumerable<(string Label, string Text)> files, params string[] moduleDirs) => throw new NotSupportedException();
        public void RunFrame(CommandBuffer cmd, Texture target, long run, long finishedRun, SpineClock clock, DebugStepCut? cut = null, bool over = false) { }
        public void Listen(long finishedRun) { }
        public void Retire(IDisposable? resource) { }
        public void Dispose() { }
    }

    private sealed class SceneStore : ISceneStore
    {
        public byte[]? Bytes;
        public string? WrittenAs;
        public bool Exists(string name) => Bytes is not null;
        public byte[]? Read(string name) => Bytes;
        public string? Write(string name, byte[] bytes) { WrittenAs = name; Bytes = bytes; return null; }
    }
}
