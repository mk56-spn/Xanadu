using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Rendering;
using Xanadu.Serialisation.Scenes;
using Xanadu.Spine;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The Shader IDE's Spine preview: a <see cref="SpineStage"/>, the same runtime the game runs a stack on, with the IDE's
/// tools around it: <see cref="DebugStepCut"/> stepping, <see cref="EditorTuning"/> scalars on the frames (and the tape), the
/// <see cref="FrameRanges.List"/> readback for VALUE/COST maps, INSPECT's pick, snapshots and the input tape.
/// </summary>
internal sealed class SpinePreview : IDisposable
{
    private static readonly OutboxId<uint> RangesOutbox = new(FrameRanges.List);
    private static readonly OutboxId<uint> LoopHitsOutbox = new(SpineLoopHits.Outbox);
    private static readonly OutboxId<uint> AssertsOutbox = new(SpineAssertHits.Outbox);
    private static readonly OutboxId<uint> BoundsOutbox = new(SpineBoundsHits.Outbox);
    private static readonly InboxId<uint> GizmoHostModeInbox = new("gizmoHostMode");
    private static readonly OutboxId<uint> GizmoEditOutbox = new("gizmoEditOut");
    private (uint Seq, string File)? _sceneSave;
    private readonly SpineInspection _inspection = new();
    private readonly SpineDataRead _data = new();
    private readonly SpineListings _listings = new();
    private readonly SpineDataRead _values = new();
    private readonly SpineStage _stage;
    private Vector2 _pointer;
    private Rect2 _area;

    /// <param name="viewer">Whether F3's GPU tab follows this preview's world while it shows a Spine stack.</param>
    public SpinePreview(CanvasRenderer renderer, Handle backdrop, bool viewer = true)
    {
        _stage = new SpineStage(renderer, backdrop, "spine ide preview") { Watched = viewer };
        Run = new WorldRun(_stage, frame =>
        {
            _inspection.Send(World!.Bridge, Plan!, _stage.Runs);
            _listings.Send(World!.Bridge, Plan!);
            Timeline.Send(World!.Bridge, Plan!, frame, _stage.Frame, Run!.Tape, Run.Cut is not null, _stage.Songs.Beat(frame));
            Search!.Send(World!.Bridge, Plan!, _stage.Runs);
        });
        Search = new WatchSearch(Run, _stage);
    }

    /// <summary>Which of the world's frames run: pause, step, ways back, the tape.</summary>
    public WorldRun Run { get; }

    /// <summary>FIND, BREAK WHEN and HISTORY on the world (<see cref="WatchSearch"/>).</summary>
    public WatchSearch Search { get; }

    /// <summary>Whether a plan runs here and is shown (not <see cref="Covered"/>).</summary>
    public bool Active => _stage.Active && !_covered;

    /// <summary>
    /// Why the world stopped: it ran past a cap or aimed at a dead entity (<see cref="SpineWorldFullException"/>). The
    /// preview stops running it, keeping its last frame, until the next compile or RESET; null while it runs.
    /// </summary>
    public string? Fault => _stage.Fault;

    public SpinePlan? Plan => _stage.Plan;

    private ISpineWorld? World => _stage.World;

    public IGpuBridge? Bridge => World?.Bridge;

    /// <summary>How full the world's caps are (<see cref="WorldGauges"/>); null before any came back.</summary>
    public SpineWorldGauges? Gauges => World?.Gauges;

    /// <summary>
    /// Runs <paramref name="plan"/>: a recompile of the stack already running keeps what it can of its world
    /// (<see cref="ISpineWorld.Load"/>), unless that world was stopped full or <paramref name="keep"/> is false
    /// (another game); returns what it kept, or null.
    /// </summary>
    public string? Show(SpinePlan plan, bool keep = true)
    {
        Covered = false;
        _listings.Forget();
        Search.Forget();
        return Run.Show(plan, keep);
    }

    public void Hide() => _stage.Hide();

    /// <summary>The stage this preview runs on (COMPARE's saved world drives it through <see cref="CompareSpineWorld"/>).</summary>
    internal SpineStage Stage => _stage;

    /// <summary>Puts <paramref name="plan"/> in as a fresh world, without the preview's transport: a follower runs it.</summary>
    public void ShowMirror(SpinePlan plan)
    {
        Covered = false;
        _stage.Show(plan, keep: false);
    }

    /// <summary>Host-side work of a follower world (draining readbacks, scenes), without its own transport.</summary>
    public void MirrorUpdate() => _stage.UpdateHost();

    /// <summary>
    /// Whether something else is shown where the world is (a canvas stack's preview): the world holds, unseen and
    /// hushed, its plan kept, and isn't <see cref="Active"/> until uncovered.
    /// </summary>
    public bool Covered
    {
        get => _covered;
        set
        {
            if (_covered == value)
                return;
            _covered = value;
            _stage.Shown(!value);
            if (value)
                _stage.Sounds.Hush();
            else if (!Run.Paused)
                _stage.Sounds.Unhush();
        }
    }

    private bool _covered;

    /// <summary>Hangs the world's picture under <paramref name="item"/> (<see cref="SpineStage.Hang"/>).</summary>
    public void Hang(Handle item) => _stage.Hang(item);

    /// <summary>The entity INSPECT picked and what it holds (<see cref="SpineInspection"/>).</summary>
    public SpineInspection Inspection => _inspection;

    /// <summary>Where the world laid out its scenes' widgets, for the UI section.</summary>
    public SpineSceneWidgets Widgets { get; } = new();

    /// <summary>What DATA watches, read back from the world (<see cref="SpineDataRead"/>).</summary>
    public SpineDataRead Data => _data;

    /// <summary>The singleton INSPECT shows the values of, read back as DATA's are.</summary>
    public SpineDataRead Values => _values;

    /// <summary>The world listed for the WORLD tree (<see cref="SpineListings"/>).</summary>
    public SpineListings Listings => _listings;

    /// <summary>What the game's frames did, for the TIMELINE (<see cref="TimelineCollect"/>).</summary>
    public TimelineCollect Timeline { get; } = new();

    /// <summary>The pixel inspector's pixel (<see cref="PixelInspect.Uniform"/>) picks what the world draws there.</summary>
    public void UseProbe(string uniform, Vector4 value)
    {
        if (uniform == PixelInspect.Uniform)
            _inspection.Aim(value.Z > 0 ? new Vector2(value.X, value.Y) : null);
    }

    /// <summary>
    /// Writes <paramref name="value"/>'s channels into <paramref name="component"/>'s <paramref name="field"/> on
    /// <paramref name="entity"/>, by name, as a world edit (<see cref="SpineEdit.Set"/>): at the next frame, or in the
    /// held one (<see cref="WorldRun.Edit"/>). A burst on one field (a drag, typing) shares a group, so it undoes as one step.
    /// </summary>
    public void Write(uint entity, string component, string field, Vector4 value)
    {
        long now = Environment.TickCount64;
        (uint, string, string) key = (entity, component, field);
        if (key != _burstKey || now - _burstAt > BurstMs)
            (_burstKey, _group) = (key, _group + 1 == 0 ? 1 : _group + 1);
        _burstAt = now;
        Run.Edit(SpineEdit.Set(entity, component, field, value, _group));
    }

    private const long BurstMs = 750;
    private (uint, string, string) _burstKey;
    private long _burstAt;
    private uint _group = (uint)Environment.TickCount | 1u;
    private uint _gizmoSeq;
    private uint _gizmoMovedGroup;

    /// <summary>
    /// The size the world renders at, shown scaled into the preview's area: one of the sizes the game runs at, to see
    /// it as it will be there. Null matches the area pixel for pixel.
    /// </summary>
    public (uint Width, uint Height)? Fixed
    {
        get => _stage.Fixed;
        set
        {
            _stage.Fixed = value;
            Run.Again();
        }
    }

    /// <summary>Where the whole picture goes when the UI section zooms it (<see cref="SpineStage.Seen"/>); null fills the area.</summary>
    public Rect2? Seen { set => _stage.Seen = value; }

    public void Place(Rect2 area)
    {
        if (area == _area)
            return;
        _area = area;
        _stage.Place(area);
        Run.Moved();
    }

    public void Update(Vector2 pointer, EditorTuning tuning)
    {
        if (Plan is not { } plan || World is null)
            return;
        _pointer = pointer;
        _stage.UpdateHost();
        if (_stage.SceneBusy)
            Run.Again();
        _inspection.Read(World.Bridge, plan);
        // Both ask for a kind's rows, of which a world answers one at a time.
        if (Widgets.Wanted)
            Widgets.Read(World.Bridge, plan, _stage.Runs, Run);
        else
            _data.Read(World.Bridge, plan, _stage.Runs, Run);
        _listings.Read(World.Bridge, plan);
        Timeline.Read(World.Bridge);
        _values.Read(World.Bridge, plan, _stage.Runs, Run);
        Search.Tick(World.Bridge, plan);
        if (_inspection.Requests || (Widgets.Wanted ? Widgets.Requests : _data.Requests) || _listings.Requests || _values.Requests)
            Run.Again();
        SyncGizmoEdits(plan);
        foreach (SpineScalarSlot s in plan.Scalars)
            if (tuning.Value(s.Name) is { } v)
                Run.Tune(s.Name, v);
    }

    private void SyncGizmoEdits(SpinePlan plan)
    {
        if (World is null || !SpineEdits.In(plan)
            || !plan.Inboxes.Any(i => i.Name == GizmoHostModeInbox.Name)
            || !plan.Outboxes.Any(o => o.Name == GizmoEditOutbox.Name))
            return;
        World.Bridge.WriteInbox(GizmoHostModeInbox, 1)[0] = 1u;
        ReadOnlySpan<uint> words = World.Bridge.ReadOutbox(GizmoEditOutbox);
        if (words.Length < 8 || words[0] == 0u)
        {
            _gizmoSeq = 0u;
            _gizmoMovedGroup = 0u;
            return;
        }
        if (words[0] == _gizmoSeq)
            return;
        _gizmoSeq = words[0];
        uint entity = words[1], isRotate = words[2], group = 0x80000000u | words[3], cancelled = words[7];
        if (cancelled != 0u)
        {
            if (_gizmoMovedGroup == group)
                Run.Edit(SpineEdit.Undo());
            _gizmoMovedGroup = 0u;
            return;
        }
        _gizmoMovedGroup = group;
        var val = new Vector4(BitConverter.UInt32BitsToSingle(words[4]), BitConverter.UInt32BitsToSingle(words[5]),
            BitConverter.UInt32BitsToSingle(words[6]), 0f);
        Run.Edit(SpineEdit.Move(entity, "Transform", isRotate != 0u ? "angles" : "offset", val, group));
    }

    /// <summary>The player's input for the world, the pointer from where <see cref="Update"/> left it.</summary>
    public void Play(MoonWorks.Input.Inputs inputs, bool keys, bool buttons) => _stage.Play(inputs, _pointer, keys, buttons);

    /// <summary>The scene the stack's scene file loaded, which SAVE SCENE writes back.</summary>
    public uint SceneId => _stage.SceneId;

    /// <summary>
    /// Asks the world to serialise <paramref name="sceneId"/> into <paramref name="file"/>: the session streams the
    /// chunks from the scene outbox and writes them through Storage. False when the plan has no scene or no store.
    /// </summary>
    public bool SaveScene(uint sceneId, string file) => _stage.SaveScene(sceneId, file);

    /// <summary>The scene notices (files saved or loaded, skipped unknown kinds, errors) since the last call.</summary>
    public List<SceneNotice> TakeSceneNotices() => _stage.TakeSceneNotices();

    /// <summary>Saves the world's file-backed <c>pool Buffer</c>s (<see cref="ISpineWorld.SaveBuffers"/>): how many will be.</summary>
    public int SaveBuffers() => World?.SaveBuffers() ?? 0;

    /// <summary>The buffer saves that finished since the last call.</summary>
    public IReadOnlyList<SpineBufferSave> TakeBufferSaves() => World?.TakeBufferSaves() ?? [];

    public void Render(CommandBuffer commands) => Run.Render(commands);

    /// <summary>The guarded loops threads ran out of spins in since the plan loaded, and how many threads (<see cref="SpineLoopHits"/>).</summary>
    public List<(XSlang.Compiler.SpineSite Site, uint Threads)> LoopHits() =>
        World is null || Plan is not { LoopSites.Count: > 0 } plan ? [] : SpineLoopHits.Read(plan.LoopSites, World.Bridge.ReadOutbox(LoopHitsOutbox));

    /// <summary>The asserts that failed since the plan loaded, how many threads, the first entity (<see cref="SpineAssertHits"/>).</summary>
    public List<(XSlang.Compiler.SpineSite Site, uint Threads, uint? Entity)> AssertHits() =>
        World is null || Plan is not { AssertSites.Count: > 0 } plan ? [] : SpineAssertHits.Read(plan.AssertSites, World.Bridge.ReadOutbox(AssertsOutbox));

    /// <summary>The indexes that went past their pool or list since the plan loaded (<see cref="SpineBoundsHits"/>).</summary>
    public List<(XSlang.Compiler.SpineSite Site, uint Times, uint Index)> BoundsHits() =>
        World is null || Plan is not { BoundsSites.Count: > 0 } plan ? [] : SpineBoundsHits.Read(plan.BoundsSites, World.Bridge.ReadOutbox(BoundsOutbox));

    public (float Low, float High)? ReadRange(int slot)
    {
        if (World is null)
            return null;
        ReadOnlySpan<uint> words = World.Bridge.ReadOutbox(RangesOutbox);
        if (words.IsEmpty)
            return null;
        return FrameRanges.Read(MemoryMarshal.AsBytes(words), slot);
    }

    public void Dispose()
    {
        Run.Pace.Dispose();
        _stage.Dispose();
    }
}
