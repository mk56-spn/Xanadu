using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Rendering;
using Xanadu.Spine;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The Shader IDE's Spine preview: a <see cref="SpineStage"/>, the same runtime the game runs a stack on, with the IDE's
/// tools around it: <see cref="DebugStepCut"/> stepping, <see cref="EditorTuning"/> scalars through the bridge, the
/// <see cref="FrameRanges.List"/> readback for VALUE/COST maps, INSPECT's pick, snapshots and the input tape.
/// </summary>
internal sealed class SpinePreview(CanvasRenderer renderer, Handle backdrop) : IDisposable
{
    private static readonly OutboxId<uint> RangesOutbox = new(FrameRanges.List);
    private static readonly OutboxId<uint> LoopHitsOutbox = new(SpineLoopHits.Outbox);
    private static readonly OutboxId<uint> AssertsOutbox = new(SpineAssertHits.Outbox);
    private static readonly OutboxId<uint> BoundsOutbox = new(SpineBoundsHits.Outbox);
    private readonly SpineInspection _inspection = new();
    private readonly SpineStage _stage = new(renderer, backdrop, "spine ide preview");
    private Vector2 _pointer;
    private int? _stepCut;

    /// <summary>The input of every frame since RESET (<see cref="InputTape"/>): REPLAY runs it again.</summary>
    public InputTape Tape { get; } = new();

    private readonly FrameRing _ring = new();

    /// <summary>A way back (<see cref="Back"/>) reached its frame: the run should hold there. Read once.</summary>
    public bool Arrived { get; private set; }

    public bool Active => _stage.Active;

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

    public int? StepCut { get => _stepCut; set => _stepCut = value; }

    /// <summary>
    /// Runs <paramref name="plan"/>: a recompile of the stack already running keeps what it can of its world
    /// (<see cref="ISpineWorld.Load"/>), unless that world was stopped full; returns what it kept, or null.
    /// </summary>
    public string? Show(SpinePlan plan)
    {
        string? kept = _stage.Show(plan);
        _ring.Use(plan);
        // A tape asked for at start (--tape=name) runs the first stack shown from RESET on it.
        if (InputTape.StartAsked is { } name)
        {
            InputTape.StartAsked = null;
            if (Tape.Load(name))
                _stage.Restart();
            else
                Console.Error.WriteLine($"no tape {InputTape.PathOf(name)}");
        }
        return kept;
    }

    public void Hide() => _stage.Hide();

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
    /// <paramref name="entity"/> at the next frame, by name (<see cref="SpineValue.SetChannels"/>); the rest of the row
    /// stays as the world has it.
    /// </summary>
    public void Write(uint entity, string component, string field, Vector4 value)
    {
        if (World is { Active: true } world && Fault is null)
            world.Add((int)entity, world.Value(component).SetChannels(field, value));
    }

    /// <summary>Snapshots the running world into the one slot the IDE keeps (taken at the next frame).</summary>
    public bool KeepState()
    {
        if (World is not { Active: true } world || Fault is not null)
            return false;
        world.Snapshot(0);
        return true;
    }

    /// <summary>
    /// Puts the kept world back at the next frame; not into a world stopped full (RESET that first). The tape no longer
    /// leads from RESET to where the world is, so it starts again.
    /// </summary>
    public bool RestoreState()
    {
        bool back = World is { Active: true } world && Fault is null && world.Restore(0);
        if (back)
        {
            Tape.Clear();
            _ring.Clear();
        }
        return back;
    }

    /// <summary>Starts the world again and forgets the tape: a new run.</summary>
    public void Reset()
    {
        Tape.Clear();
        _ring.Clear();
        _stage.Restart();
    }

    /// <summary>
    /// Goes back <paramref name="seconds"/> of the run (<see cref="FrameRing"/>): the world from the ring's snapshot
    /// before it, replayed up to it and held there (<see cref="Arrived"/>). False when the ring doesn't reach.
    /// </summary>
    public bool Back(float seconds)
    {
        if (World is not { Active: true } world || Fault is not null || (Tape.Replaying && !Tape.AtStop))
            return false;
        return _ring.Back(world, Tape, Tape.Before(seconds));
    }

    /// <summary>Whether the run got back to its frame since the last call.</summary>
    public bool TakeArrived()
    {
        bool arrived = Arrived;
        Arrived = false;
        return arrived;
    }

    /// <summary>Starts the world again and runs it on the tape (<see cref="InputTape"/>), then on live input.</summary>
    public void Replay()
    {
        Tape.Replay();
        _ring.Clear();
        _stage.Restart();
    }

    /// <summary>
    /// The size the world renders at, shown scaled into the preview's area: one of the sizes the game runs at, to see
    /// it as it will be there. Null matches the area pixel for pixel.
    /// </summary>
    public (uint Width, uint Height)? Fixed { get => _stage.Fixed; set => _stage.Fixed = value; }

    public void Place(Rect2 area) => _stage.Place(area);

    /// <summary>The preview's clock this frame (<see cref="SpineStage.UseClock"/>).</summary>
    public void UseClock(float seconds) => _stage.UseClock(seconds);

    public void Update(Vector2 pointer, EditorTuning tuning)
    {
        if (Plan is not { } plan || World is null)
            return;
        _pointer = pointer;
        IGpuBridge bridge = World.Bridge;
        foreach (SpineScalarSlot s in plan.Scalars)
        {
            if (tuning.Value(s.Name) is not { } v)
                continue;
            switch (s.Size)
            {
                case 4 when s.Type.StartsWith("uint", StringComparison.Ordinal):
                    uint whole = (uint)Math.Max(0f, MathF.Round(v.X));
                    bridge.SetScalar(s.Name, in whole);
                    break;
                case 4 when s.Type.StartsWith("int", StringComparison.Ordinal):
                    int signed = (int)MathF.Round(v.X);
                    bridge.SetScalar(s.Name, in signed);
                    break;
                case 4:
                    float f = v.X;
                    bridge.SetScalar(s.Name, in f);
                    break;
                case 8:
                    var v2 = new Vector2(v.X, v.Y);
                    bridge.SetScalar(s.Name, in v2);
                    break;
                case 12:
                    var v3 = new Vector3(v.X, v.Y, v.Z);
                    bridge.SetScalar(s.Name, in v3);
                    break;
                default:
                    bridge.SetScalar(s.Name, in v);
                    break;
            }
        }
    }

    /// <summary>The player's input for the world, the pointer from where <see cref="Update"/> left it.</summary>
    public void Play(MoonWorks.Input.Inputs inputs, bool keys, bool buttons) => _stage.Play(inputs, _pointer, keys, buttons);

    /// <summary>Saves the world's file-backed <c>pool Buffer</c>s (<see cref="ISpineWorld.SaveBuffers"/>): how many will be.</summary>
    public int SaveBuffers() => World?.SaveBuffers() ?? 0;

    /// <summary>The buffer saves that finished since the last call.</summary>
    public IReadOnlyList<SpineBufferSave> TakeBufferSaves() => World?.TakeBufferSaves() ?? [];

    public void Render(CommandBuffer commands)
    {
        if (Plan is not { } plan || World is null || Fault is not null)
            return;
        _inspection.Run(World.Bridge, plan);
        if (Tape.AtStop)
        {
            // Back at the frame asked for: held there until the run plays on.
            Arrived = true;
            return;
        }
        if (!Tape.Replaying)
            _ring.Before(World, Tape.Count);
        (SpineInputFrame input, float time, float dt) = Tape.Next(_stage.Live, _stage.Time, _stage.Dt);
        _stage.Run(commands, input, time, dt, _stepCut is { } s ? new DebugStepCut(s) : null);
    }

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

    public void Dispose() => _stage.Dispose();
}
