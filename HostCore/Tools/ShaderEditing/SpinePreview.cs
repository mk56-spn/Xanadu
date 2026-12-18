using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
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
    private static readonly OutboxId<uint> SceneOutbox = new(SpineScene.Outbox);
    private (uint Seq, string File)? _sceneSave;
    private readonly SpineInspection _inspection = new();
    private readonly CanvasRenderer _renderer;
    private readonly SpineStage _stage;
    private readonly bool _viewer;
    private Vector2 _pointer;
    private Rect2 _area;

    /// <param name="viewer">Whether F3's GPU tab follows this preview's world while it shows a Spine stack.</param>
    public SpinePreview(CanvasRenderer renderer, Handle backdrop, bool viewer = true)
    {
        _renderer = renderer;
        _viewer = viewer;
        _stage = new SpineStage(renderer, backdrop, "spine ide preview");
        Run = new WorldRun(_stage, () => _inspection.Send(World!.Bridge, Plan!, _stage.Runs));
    }

    /// <summary>Which of the world's frames run: pause, step, ways back, the tape.</summary>
    public WorldRun Run { get; }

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
        string? kept = Run.Show(plan, keep);
        if (_viewer)
            _renderer.Viewer?.World = _stage.World;
        World?.Bridge.ReadOutbox(SceneOutbox);
        return kept;
    }

    public void Hide()
    {
        Unhook();
        _stage.Hide();
    }

    /// <summary>Stops F3 following this preview's world, when it is the one it follows.</summary>
    private void Unhook()
    {
        if (_viewer && _renderer.Viewer is { } viewer && ReferenceEquals(viewer.World, _stage.World))
            viewer.World = null;
    }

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

    /// <summary>The pixel inspector's pixel (<see cref="PixelInspect.Uniform"/>) picks what the world draws there.</summary>
    public void UseProbe(string uniform, Vector4 value)
    {
        if (uniform == PixelInspect.Uniform)
            _inspection.Aim(value.Z > 0 ? new Vector2(value.X, value.Y) : null);
    }

    /// <summary>
    /// Writes <paramref name="value"/>'s channels into <paramref name="component"/>'s <paramref name="field"/> on
    /// <paramref name="entity"/>, by name (<see cref="SpineValue.SetChannels"/>): at the next frame, or in the held one
    /// (<see cref="WorldRun.Edit"/>); the rest of the row stays as the world has it.
    /// </summary>
    public void Write(uint entity, string component, string field, Vector4 value) =>
        Run.Edit(new SpineEdit(entity, component, field, value));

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
        _inspection.Read(World.Bridge, plan);
        World.Bridge.ReadOutbox(SceneOutbox);
        if (_inspection.Asks)
            Run.Again();
        foreach (SpineScalarSlot s in plan.Scalars)
            if (tuning.Value(s.Name) is { } v)
                Run.Tune(s.Name, v);
    }

    /// <summary>The player's input for the world, the pointer from where <see cref="Update"/> left it.</summary>
    public void Play(MoonWorks.Input.Inputs inputs, bool keys, bool buttons) => _stage.Play(inputs, _pointer, keys, buttons);

    /// <summary>The scene the stack's scene file loaded, which SAVE SCENE writes back.</summary>
    public uint SceneId => _stage.SceneId;

    /// <summary>
    /// Asks the world to serialise <paramref name="sceneId"/> for <paramref name="file"/>: the world writes its file
    /// words to the scene outbox and <see cref="TakeSceneSave"/> writes them through Storage. False when the plan has no
    /// scene or no store is installed.
    /// </summary>
    public bool SaveScene(uint sceneId, string file)
    {
        if (World is null || Plan?.Saved.SceneId is null || Scenes.Store is null)
            return false;
        uint seq = _stage.RequestSceneSave(sceneId);
        if (seq == 0)
            return false;
        _sceneSave = (seq, file);
        return true;
    }

    /// <summary>The scene save asked for that has come back since the last call, or null while the GPU still works on it.</summary>
    public (string File, bool Ok, int Words, string? Problem)? TakeSceneSave()
    {
        if (_sceneSave is not var (seq, file) || World is null)
            return null;
        SpineScene.SaveFile? saved = SpineScene.SaveFileOf(World.Bridge.ReadOutbox(SceneOutbox));
        if (saved is not { } got || got.Number != seq)
            return null;
        _sceneSave = null;
        if (!got.Ok || got.Words.Length == 0)
            return (file, false, 0, "the GPU couldn't serialise the scene (the scene outbox is too small)");
        byte[] bytes = SceneBinary.ToBytes(got.Words);
        try
        {
            SceneBinary.Read(bytes);
        }
        catch (SceneFormatException error)
        {
            return (file, false, 0, error.Message);
        }
        if (Scenes.Store is not { } store)
            return (file, false, 0, "no scene store is installed");
        string? problem = store.Write(file, bytes);
        return (file, problem is null, got.Words.Length, problem);
    }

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
        Unhook();
        _stage.Dispose();
    }
}
