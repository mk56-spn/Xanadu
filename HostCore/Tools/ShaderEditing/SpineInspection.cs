using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Pick and inspect on a Spine stack (Docs/xslang/spine.md §12.4, <see cref="SpinePick"/>): the pixel inspector's pixel
/// is sent to the world, which reads back the entities its looks drew there; a few frames after the pixel moves, the
/// nearest becomes the inspected entity, which stays inspected as it moves until another pick. Its components and tags
/// come back every frame (<see cref="Picked"/>).
/// </summary>
internal sealed class SpineInspection
{
    private static readonly OutboxId<uint> PickedOutbox = new(SpinePick.Picked), RowsOutbox = new(SpinePick.Rows);

    /// <summary>Frames before what comes back is from the new pixel (the readback runs a few frames late).</summary>
    private const int Settle = 6;

    /// <summary>Frames after which a pixel nothing is drawn at inspects nothing.</summary>
    private const int GiveUp = 30;

    private uint _pixel;
    private int _waited = -1;

    /// <summary>The inspected entity's id + 1; 0 for none.</summary>
    public uint Entity { get; private set; }

    /// <summary>The entities drawn at the pixel, nearest first.</summary>
    public IReadOnlyList<uint> Under { get; private set; } = [];

    /// <summary>What the inspected entity holds; null when there is none or it is gone.</summary>
    public SpinePicked? Picked { get; private set; }

    /// <summary>The pixel on the world's target to pick at; null when the inspector is off, which drops the inspected entity.</summary>
    public void Aim(Vector2? pixel)
    {
        uint packed = pixel is { X: >= 0 and < 65534, Y: >= 0 and < 65534 } p ? (((uint)p.Y + 1) << 16) | ((uint)p.X + 1) : 0u;
        if (packed == _pixel)
            return;
        _pixel = packed;
        _waited = packed == 0 ? -1 : 0;
        if (packed == 0)
            (Entity, Under, Picked) = (0, [], null);
    }

    /// <summary>Inspects entity <paramref name="id"/> (one of <see cref="Under"/>, pressed), until the next pick.</summary>
    public void Choose(uint id) => (Entity, _waited) = (id + 1, -1);

    /// <summary>Each frame before the world runs: sends the pixel and the inspected entity, and reads what came back.</summary>
    public void Run(IGpuBridge bridge, SpinePlan plan)
    {
        if (!plan.Outboxes.Any(o => o.Name == SpinePick.Picked))
            return;
        bridge.SetScalar(SpinePick.Pixel, in _pixel);
        uint entity = Entity;
        bridge.SetScalar(SpinePick.Inspected, in entity);
        if (_pixel == 0)
            return;
        Under = SpinePick.Under(bridge.ReadOutbox(PickedOutbox));
        if (_waited >= 0 && ++_waited > Settle)
        {
            if (Under.Count > 0)
                (Entity, _waited) = (Under[0] + 1, -1);
            else if (_waited > GiveUp)
                (Entity, _waited) = (0, -1);
        }
        Picked = Entity == 0 ? null : SpinePick.Read(plan, bridge.ReadOutbox(RowsOutbox));
    }
}
