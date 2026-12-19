using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Pick and inspect on a Spine stack (Docs/xslang/spine.md §12.4, <see cref="SpinePick"/>): the pixel inspector's pixel
/// is sent to the world, which reads back the entities its looks drew there; once the frame the pixel was sent with comes
/// back, the nearest becomes the inspected entity, which stays inspected as it moves until another pick. Its components,
/// tags, relations and tree place come back every frame (<see cref="Picked"/>).
/// </summary>
internal sealed class SpineInspection
{
    private static readonly OutboxId<uint> PickedOutbox = new(SpinePick.Picked), RowsOutbox = new(SpinePick.Rows);

    private uint _pixel;

    /// <summary>What the world was last sent, and the frames (<see cref="SpineStage.Runs"/>) that answer it first.</summary>
    private (uint Pixel, uint Entity) _sent;
    private long _pixelRun, _entityRun;
    private bool _picking;

    /// <summary>The inspected entity's id + 1; 0 for none.</summary>
    public uint Entity { get; private set; }

    /// <summary>The entities drawn at the pixel, nearest first.</summary>
    public IReadOnlyList<uint> Under { get; private set; } = [];

    /// <summary>What the inspected entity holds; null when there is none or it is gone.</summary>
    public SpinePicked? Picked { get; private set; }

    /// <summary>Whether the world hasn't been asked yet what is wanted now: a world held still has to run its frame again for it.</summary>
    public bool Requests => Waiting || _picking;

    private bool Waiting => _sent != (_pixel, Entity);

    /// <summary>The pixel on the world's target to pick at; null when the inspector is off, which drops the inspected entity.</summary>
    public void Aim(Vector2? pixel)
    {
        uint packed = pixel is { X: >= 0 and < 65534, Y: >= 0 and < 65534 } p ? (((uint)p.Y + 1) << 16) | ((uint)p.X + 1) : 0u;
        if (packed == _pixel)
            return;
        _pixel = packed;
        _picking = packed != 0;
        if (packed == 0)
            (Entity, Under, Picked) = (0, [], null);
    }

    /// <summary>Inspects entity <paramref name="id"/> (one of <see cref="Under"/> pressed, or picked in the WORLD tree), until the next pick.</summary>
    public void Choose(uint id) => (Entity, _picking) = (id + 1, false);

    private static bool HasPickOutbox(SpinePlan plan) => plan.Outboxes.Any(o => o.Name == SpinePick.Picked);

    /// <summary>Before frame <paramref name="run"/>: sends the pixel and the inspected entity with it.</summary>
    public void Send(IGpuBridge bridge, SpinePlan plan, long run)
    {
        if (!HasPickOutbox(plan))
            return;
        if (_sent.Pixel != _pixel)
            _pixelRun = run;
        if (_sent.Entity != Entity)
            _entityRun = run;
        _sent = (_pixel, Entity);
        bridge.SetScalar(SpinePick.Pixel, in _sent.Pixel);
        bridge.SetScalar(SpinePick.Inspected, in _sent.Entity);
        // Read before the frame that answers, so it copies them out.
        bridge.ReadOutbox(PickedOutbox);
        bridge.ReadOutbox(RowsOutbox);
    }

    /// <summary>Each host frame: takes in what finished frames answered.</summary>
    public void Read(IGpuBridge bridge, SpinePlan plan)
    {
        if (Waiting || !HasPickOutbox(plan))
            return;
        // Without a pixel (INSPECT off) an entity picked otherwise (the WORLD tree) is still read.
        if (_pixel != 0 && bridge.OutboxFrame >= _pixelRun)
        {
            Under = SpinePick.Under(bridge.ReadOutbox(PickedOutbox));
            // A frame's first answer can be empty before its draw reached the pixel: one more frame decides nothing is there.
            if (_picking && (Under.Count > 0 || bridge.OutboxFrame > _pixelRun))
                (Entity, _picking) = (Under.Count > 0 ? Under[0] + 1 : 0, false);
        }
        if (Entity == 0)
            Picked = null;
        else if (!Requests && bridge.OutboxFrame >= _entityRun)
            Picked = SpinePick.Read(plan, bridge.ReadOutbox(RowsOutbox));
    }
}
