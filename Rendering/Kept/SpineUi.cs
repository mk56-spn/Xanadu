using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Rendering.Text;
using Xanadu.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Color = Xanadu.Core.Maths.Color;

namespace Xanadu.Rendering.Kept;

/// <summary>A resident tree's rows kept in the host's GPU world too: its tree there, and what was last sent of it.</summary>
internal struct SpineRows(SpineResidentTree tree) : IComponent
{
    public SpineResidentTree Tree = tree;

    /// <summary>The frame the mount was last drawn, as last seen.</summary>
    public long SeenFrame = -1;

    /// <summary>Slots whose row carried a <c>CanvasItem</c> after the last frame.</summary>
    public bool[] Had = [];
}

/// <summary>
/// Stage 1 of the switch (Docs/xslang/spine.md §8.6): every UI mount's tree is kept twice, as the host's and as rows
/// in the host's GPU world (<see cref="ResidentTee"/>), and the layers at <see cref="UiLayers.OnSpine"/> and above draw
/// there. Each frame it sends the rows whose recording or <c>CanvasItem</c> changed (<see cref="SpineRecordings"/>),
/// each item with its z, and takes the item off rows no longer drawn. The paint order across the mounts, where each row's primitives land and the runs
/// between looks are worked out on the GPU (<c>engine.canvas</c>'s <c>canvas_order_*</c>), not here.
/// </summary>
internal sealed class SpineUi(ISpineWorld world, EntityStore store, Dictionary<ulong, Texture> textures, Func<TextAtlas?> glyphs)
{
    private const uint NoTexture = 0xFFFF;

    /// <summary>engine.canvas's <c>MaxCanvasPrims</c>: the most primitives its lists hold.</summary>
    private const int MostPrimitives = 65536;

    /// <summary>engine.canvas's <c>MaxCanvasRuns</c>: the looks a frame holds are one fewer.</summary>
    private const int MostRuns = 256;

    /// <summary>One mount this frame: its trees, and whether it was drawn since the last frame sent.</summary>
    private readonly record struct Mount(HostResidentTree Host, SpineResidentTree Spine, bool[] Had, bool Shown);

    /// <summary>One row drawn this frame: its mount, slot, item and z in its tree, and whether its material's look draws it.</summary>
    private readonly record struct Drawn(int Mount, int Slot, CanvasItem Item, int Z, bool Look = false);

    private SpineResidentTrees? _trees;
    private readonly ArchetypeQuery<ResidentGpu, SpineRows> _mountQuery = store.Query<ResidentGpu, SpineRows>();
    private readonly List<Mount> _mounts = [];
    private readonly List<Drawn> _drawn = [];
    private readonly SpineLooks _looks = new(world, id => textures.TryGetValue(id, out Texture? t) ? world.Sampled(t) : 0u);
    private readonly SpineRecordings _recordings = new(world, textures, glyphs);
    private readonly List<SpineCanvasItemRow> _rows = [];
    private int[] _homes = [];
    private readonly List<(int Mount, int Slot)> _gone = [];
    private bool[] _has = [];

    /// <summary>The rows drawn with their material's look, and the materials still waiting for a port.</summary>
    public SpineLooks Looks => _looks;

    /// <summary>A new tree's face: a tee onto the GPU world while the world is up, else the tree itself.</summary>
    public IResidentTree Face(HostResidentTree tree)
    {
        if (!world.Active)
            return tree;

        _trees ??= new SpineResidentTrees(world.Bridge);
        SpineResidentTree spine = _trees.Take();
        spine.Watch(tree.Rows.Hidden);
        tree.SpineFrom = UiLayers.OnSpine;
        tree.Looks = _looks.Has;
        tree.Gpu.AddComponent(new SpineRows(spine));
        return new ResidentTee(tree, spine);
    }

    /// <summary>
    /// Its mount went: every row is given back, and leaves the world with the next flush unless the next mount takes
    /// its slot first (a despawn and a row for one entity never go up in the same frame).
    /// </summary>
    public void Dropped(HostResidentTree tree)
    {
        if (_trees is not null && tree.Gpu.TryGetComponent(out SpineRows rows))
            _trees.Release(rows.Tree);
    }

    /// <summary>The frame's rows, recordings, items and theme table, staged for the world's next frame.</summary>
    public void Send(long frame, Vector4[] paints)
    {
        if (_trees is null)
            return;

        _mounts.Clear();
        _mountQuery.Each(new GatherMounts(_mounts));

        _looks.Begin();
        _recordings.Begin();
        Collect();
        SendItems();
        foreach (Drawn drawn in _drawn)
            if (drawn.Look)
                _looks.Show(_mounts[drawn.Mount].Spine.EntityOf(drawn.Slot), drawn.Item.Material!);
        _looks.End();
        _trees.Flush(frame);

        IGpuBridge bridge = world.Bridge;
        paints.CopyTo(bridge.WriteInbox(SpineCanvasBridge.CanvasPaints, paints.Length));
        bridge.SetScalar("canvasPaintStride", (uint)UiPaint.Stride);
        bridge.SetScalar("canvasTreeCount", (uint)_trees.Count);
        uint glyphPages = glyphs()?.Layers is { } layers ? world.Sampled(layers, layers: true) : 0u;
        bridge.SetScalar("canvasGlyphAtlasIdx", glyphPages);
    }

    /// <summary>The rows the world draws, up to what its lists hold (rows past it are left out, as the GPU would leave them).</summary>
    private void Collect()
    {
        _drawn.Clear();
        int total = 0, looks = 0;
        for (int m = 0; m < _mounts.Count; m++)
        {
            Mount mount = _mounts[m];
            if (!mount.Shown)
                continue;

            foreach (int slot in mount.Spine.Painted())
            {
                if (mount.Host.ItemAt(slot) is not { Visible: true } item)
                    continue;
                int z = mount.Spine.ZOf(slot);
                if (!mount.Host.OnSpine(slot, z))
                {
                    // One above the line whose material has no port yet stays on the old path, and is counted.
                    if (z >= mount.Host.SpineFrom && ForeignPlace.OnlyMaterial(item))
                        _looks.Wait(item.Material!);
                }
                else if (mount.Host.IsLook(slot))
                {
                    if (++looks >= MostRuns)
                        throw new InvalidOperationException($"spine: more than {MostRuns - 1} looks in one frame (engine.canvas MaxCanvasRuns)");
                    _drawn.Add(new Drawn(m, slot, item, z, Look: true));
                }
                else if (item.Primitives.Count > 0 && total + item.Primitives.Count <= MostPrimitives)
                {
                    _drawn.Add(new Drawn(m, slot, item, z));
                    total += item.Primitives.Count;
                }
            }
        }
    }

    /// <summary>
    /// The frame's changed recordings, and the drawn rows' items that changed, each with where its recording is kept;
    /// rows no longer drawn lose theirs. When the kept list fills, a new round sends every recording drawn again, and a
    /// row that still has no room is sent with none.
    /// </summary>
    private void SendItems()
    {
        FindGone();
        if (_homes.Length < _drawn.Count)
            _homes = new int[Math.Max(_drawn.Count, _homes.Length * 2)];
        if (!Place())
        {
            _recordings.Restart();
            Place();
        }

        _rows.Clear();
        for (int i = 0; i < _drawn.Count; i++)
        {
            Drawn drawn = _drawn[i];
            Mount mount = _mounts[drawn.Mount];
            SpineCanvasItemRow row = drawn.Look ? LookRow(mount, drawn) : Row(mount, drawn, (uint)Math.Max(_homes[i], 0));
            if (!drawn.Look && _homes[i] < 0)
                row.PoolCount = 0;
            if (_recordings.RowChanged(row.Entity, mount.Spine.GenerationOf(drawn.Slot), row))
                _rows.Add(row);
        }

        foreach ((int m, int slot) in _gone)
        {
            uint entity = _mounts[m].Spine.EntityOf(slot);
            _recordings.Forget(entity);
            _rows.Add(new SpineCanvasItemRow { Entity = entity, Flags = SpineCanvasItemRow.Gone });
        }

        IGpuBridge bridge = world.Bridge;
        _recordings.Send(bridge);
        CollectionsMarshal.AsSpan(_rows).CopyTo(bridge.WriteInbox(SpineCanvasBridge.CanvasItems, _rows.Count));
    }

    /// <summary>Where each drawn row's recording is kept, sent if it changed; false when the kept list filled.</summary>
    private bool Place()
    {
        bool fitted = true;
        for (int i = 0; i < _drawn.Count; i++)
        {
            Drawn drawn = _drawn[i];
            _homes[i] = drawn.Look ? 0 : _recordings.Place(_mounts[drawn.Mount].Spine.EntityOf(drawn.Slot), drawn.Item);
            fitted &= _homes[i] >= 0;
        }

        return fitted;
    }

    /// <summary>
    /// A look row: its own place and tint, no primitives, and its first primitive's colour (a theme role the GPU
    /// resolves), which colours its look as it coloured the old stack's.
    /// </summary>
    private static SpineCanvasItemRow LookRow(Mount mount, Drawn drawn)
    {
        GpuPrimitive first = default;
        if (drawn.Item.Primitives.Count > 0)
            drawn.Item.Primitives[0].Write(ref first, NoTexture);
        else
            first.C0a = first.C0b = 0x3C003C00u;
        SpineCanvasItemRow row = Row(mount, drawn, 0) with { PoolCount = 0, LookColourLo = first.C0a, LookColourHi = first.C0b };
        row.ItemClips |= SpineCanvasItemRow.IsLook;
        return row;
    }

    /// <summary>Each mount's rows that carried a <c>CanvasItem</c> and no longer do; what each carries now becomes what it had.</summary>
    private void FindGone()
    {
        _gone.Clear();
        for (int m = 0; m < _mounts.Count; m++)
        {
            (_, SpineResidentTree spine, bool[] had, _) = _mounts[m];
            if (_has.Length < had.Length)
                _has = new bool[had.Length];
            Span<bool> has = _has.AsSpan(0, had.Length);
            has.Clear();
            foreach (Drawn drawn in _drawn)
                if (drawn.Mount == m)
                    has[drawn.Slot] = true;

            for (int slot = 0; slot < had.Length; slot++)
                if (had[slot] && !has[slot] && spine.IsAlive(slot))
                    _gone.Add((m, slot));
            has.CopyTo(had);
        }
    }

    private static SpineCanvasItemRow Row(Mount mount, Drawn drawn, uint at)
    {
        CanvasItem item = drawn.Item;
        int slot = drawn.Slot;
        Transform2D t = item.Transform;
        Color tint = item.Modulate * item.SelfModulate;
        ResidentPaint paint = mount.Spine.PaintOf(slot);
        Rect2 cut = item.CustomRect;
        return new SpineCanvasItemRow
        {
            Entity = mount.Spine.EntityOf(slot),
            Basis = new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y),
            Origin = new Vector4(t.Origin.X, t.Origin.Y, 0f, 0f),
            Tint = new Vector4(tint.R, tint.G, tint.B, tint.A),
            Clip = new Vector4(cut.Position.X, cut.Position.Y, cut.End.X, cut.End.Y),
            PoolFirst = at,
            PoolCount = (uint)item.Primitives.Count,
            ItemClips = item is { Clip: true, UseCustomRect: true } ? SpineCanvasItemRow.Clips : 0u,
            TakesInput = mount.Host.Rows.Get(ResidentColumns.TakesInput, slot, 0u),
            Theme = paint.Theme,
            State = paint.State,
            HoverAtBits = BitConverter.SingleToUInt32Bits(paint.HoverAt),
            PressAtBits = BitConverter.SingleToUInt32Bits(paint.PressAt),
            DrawnBox = mount.Host.Rows.Get(ResidentColumns.DrawnBoxes, slot, Vector4.Zero),
            Z = drawn.Z,
        };
    }

    /// <summary>
    /// Each kept tree's mount: placed, tinted and cut as the walk last drew it, and whether it was drawn since the last
    /// frame sent (a mount not drawn sends no items, so its rows let go of theirs).
    /// </summary>
    private readonly struct GatherMounts(List<Mount> mounts) : IEach<ResidentGpu, SpineRows>
    {
        public void Execute(ref ResidentGpu gpu, ref SpineRows rows)
        {
            bool shown = gpu.DrawnFrame != rows.SeenFrame;
            rows.SeenFrame = gpu.DrawnFrame;
            if (rows.Had.Length < rows.Tree.SlotCount)
                Array.Resize(ref rows.Had, Math.Max(rows.Tree.SlotCount, rows.Had.Length * 2));

            Transform2D t = gpu.Transform;
            Color m = gpu.Modulate;
            Rect c = gpu.Clip;
            rows.Tree.SetMount(new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y), t.Origin, new Vector4(m.R, m.G, m.B, m.A),
                new Vector4(c.X, c.Y, c.X + c.W, c.Y + c.H), gpu.Z, (uint)gpu.Sequence);
            mounts.Add(new Mount(gpu.Tree, rows.Tree, rows.Had, shown));
        }
    }
}
