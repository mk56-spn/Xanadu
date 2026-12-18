using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Host;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A second world that follows a <see cref="WorldRun"/> frame for frame (COMPARE's saved Spine stack, Docs/engine.md
/// §4): every frame the run sends, it is fed the same <see cref="SpineFrame"/> at the same frame index, catching up from
/// the run's tape when it joins or is put back; snapshots, restores and tuned values are mirrored so the two worlds show
/// the same moment.
/// </summary>
internal interface IWorldMirror
{
    /// <summary>The mirror has a plan and a world to run on.</summary>
    bool Available { get; }

    void Snapshot(int slot, bool spill = false, bool now = false);

    void Forget(int slot);

    void Restore(int slot);

    void Spill(int slot) { }

    SpineSnapshotInfo? SnapshotInfo(int slot);

    void Tune(IEnumerable<SpineTune> tunes);

    /// <summary>
    /// Runs the run's frame <paramref name="frameIndex"/>, catching up on the frames before it from
    /// <paramref name="frameAt"/> when it is behind (or starting over when it is ahead or a restore no longer fits).
    /// </summary>
    void Sync(CommandBuffer commands, uint frameIndex, Func<int, SpineFrame?> frameAt, SpineFrame frame, DebugStepCut? cut);

    /// <summary>The run started over from nothing: the mirror's world starts over too and forgets what it kept.</summary>
    void Reset();
}
