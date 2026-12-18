using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// COMPARE's saved Spine stack (Docs/engine.md §4): its own <see cref="SpineStage"/> and world, shown in the saved
/// side of the split and driven by the edited run's frames through <see cref="IWorldMirror"/>. It is muted (its sounds
/// never play), compiles with the normal Spine plan cache, and any error it hits is kept in <see cref="Problem"/>
/// rather than thrown at the tool.
/// </summary>
internal sealed class CompareSpineWorld(SpinePreview spine) : IWorldMirror
{
    private readonly SpinePreview _spine = spine;
    private readonly List<Op> _pending = [];
    private readonly HashSet<int> _slots = [];
    private uint _frame;
    private string? _problem;
    private bool _shown;

    private enum OpKind { Snapshot, Forget, Restore }

    private readonly record struct Op(OpKind Kind, int Slot, bool Spill, bool Now);

    private SpineStage Stage => _spine.Stage;

    /// <summary>Why the saved stack stopped (a runtime fault or show error), or null.</summary>
    public string? Problem => _problem ?? _spine.Fault;

    public bool Available => _shown && _spine.Plan is not null && Stage.World is not null && Stage.Active;

    /// <summary>Where the saved stack's picture renders: the edited preview's fixed size, or the square's own pixels.</summary>
    public (uint Width, uint Height)? Fixed
    {
        get => Stage.Fixed;
        set => Stage.Fixed = value;
    }

    /// <summary>Puts the saved plan in as a fresh world, letting go of the old plan's slots and state.</summary>
    public void Show(SpinePlan plan)
    {
        Stage.Muted = true;
        ForgetSlots();
        _pending.Clear();
        _frame = 0;
        _problem = null;
        try
        {
            _spine.ShowMirror(plan);
            _shown = true;
        }
        catch (Exception error)
        {
            _problem = error.Message;
            _shown = false;
        }
    }

    /// <summary>Each host frame: drains what the saved world finished and carries out its host-side scene work.</summary>
    public void UpdateHost()
    {
        if (!Available || Stage.Fault is not null)
            return;
        try
        {
            _spine.MirrorUpdate();
        }
        catch (Exception error)
        {
            _problem = error.Message;
        }
    }

    public void Snapshot(int slot, bool spill = false, bool now = false)
    {
        if (!Available)
            return;
        _pending.Add(new Op(OpKind.Snapshot, slot, spill, now));
        _slots.Add(slot);
    }

    public void Forget(int slot)
    {
        _pending.RemoveAll(op => op.Slot == slot);
        if (!_slots.Remove(slot) || !Available)
            return;
        Stage.World?.Forget(slot);
    }

    public void Restore(int slot)
    {
        if (!Available)
            return;
        _pending.Add(new Op(OpKind.Restore, slot, false, false));
    }

    public SpineSnapshotInfo? SnapshotInfo(int slot) => Available ? Stage.World?.SnapshotInfo(slot) : null;

    public void Tune(IEnumerable<SpineTune> tunes)
    {
        if (Available)
            Stage.Tune(tunes);
    }

    public void Reset()
    {
        _pending.Clear();
        _frame = 0;
        _problem = null;
        if (!_shown || Stage.Plan is null)
            return;
        ForgetSlots();
        try
        {
            Stage.Restart();
        }
        catch (Exception error)
        {
            _problem = error.Message;
        }
    }

    public void Sync(CommandBuffer commands, uint frameIndex, Func<int, SpineFrame?> frameAt, SpineFrame frame, DebugStepCut? cut)
    {
        if (!Available)
        {
            _pending.Clear();
            return;
        }
        if (Stage.Fault is { } fault)
        {
            _problem ??= fault;
            _pending.Clear();
            _frame = frameIndex + 1;
            return;
        }
        if (_pending.Exists(op => op.Kind == OpKind.Restore))
        {
            bool fits = true;
            foreach (Op op in _pending)
            {
                if (op.Kind == OpKind.Restore && Stage.World is { } world && !world.HasSnapshot(op.Slot))
                    fits = false;
            }
            if (fits)
            {
                Flush();
                _frame = frameIndex;
                RunFrame(commands, frameIndex, frame, cut);
                _frame = frameIndex + 1;
                if (Stage.Fault is { } stopped)
                    _problem ??= stopped;
                return;
            }
            // The snapshot never reached the saved world (compare started after it was taken): rebuild that moment
            // from the tape instead.
            _pending.RemoveAll(op => op.Kind == OpKind.Restore);
            ResetWorld();
            Replay(commands, frameIndex, frameAt);
            Flush();
            RunFrame(commands, frameIndex, frame, cut);
            _frame = frameIndex + 1;
            if (Stage.Fault is { } stopped2)
                _problem ??= stopped2;
            return;
        }

        if (_frame != frameIndex)
        {
            if (_frame > frameIndex)
            {
                ResetWorld();
                Replay(commands, frameIndex, frameAt);
            }
            else
                Replay(commands, frameIndex, frameAt);
        }
        Flush();
        RunFrame(commands, frameIndex, frame, cut);
        _frame = frameIndex + 1;
        if (Stage.Fault is { } stopped3)
            _problem ??= stopped3;
    }

    private void Flush()
    {
        if (Stage.World is not { } world)
        {
            _pending.Clear();
            return;
        }
        foreach (Op op in _pending)
        {
            switch (op.Kind)
            {
                case OpKind.Snapshot:
                    world.Snapshot(op.Slot, op.Spill, op.Now);
                    _slots.Add(op.Slot);
                    break;
                case OpKind.Forget:
                    world.Forget(op.Slot);
                    _slots.Remove(op.Slot);
                    break;
                case OpKind.Restore:
                    if (world.Restore(op.Slot))
                        Stage.SceneRestored();
                    break;
            }
        }
        _pending.Clear();
    }

    private void ResetWorld()
    {
        ForgetSlots();
        _frame = 0;
        if (Stage.Plan is null)
            return;
        try
        {
            Stage.Restart();
        }
        catch (Exception error)
        {
            _problem = error.Message;
        }
    }

    private void ForgetSlots()
    {
        if (Stage.World is { } world)
        {
            foreach (int slot in _slots)
                world.Forget(slot);
        }
        _slots.Clear();
    }

    private void Replay(CommandBuffer commands, uint target, Func<int, SpineFrame?> frameAt)
    {
        while (_frame < target)
        {
            if (Stage.Fault is not null || _problem is not null)
            {
                _frame = target;
                return;
            }
            if (frameAt((int)_frame) is not { } old)
            {
                // The tape doesn't reach this frame (a world loaded part way through): skip to the same index.
                _frame = target;
                return;
            }
            RunFrame(commands, _frame, old, null);
            _frame++;
        }
    }

    private void RunFrame(CommandBuffer commands, uint index, SpineFrame frame, DebugStepCut? cut)
    {
        try
        {
            Stage.Frame = index;
            Stage.Run(commands, frame, cut);
        }
        catch (Exception error)
        {
            _problem = error.Message;
        }
    }
}
