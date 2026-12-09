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
/// there. Each frame it sends those rows' recordings into <c>canvasPoolIn</c> and their <c>CanvasItem</c>s, all of them
/// to begin with, in one paint order across the mounts, with where each lands in the frame's lists.
/// </summary>
internal sealed class SpineUi(ISpineWorld world, EntityStore store, Dictionary<ulong, Texture> textures, Func<TextAtlas?> glyphs)
{
    private const uint NoTexture = 0xFFFF, GlyphLayer = 0x8000;

    /// <summary>engine.canvas's <c>MaxCanvasPrims</c>: the most primitives its lists hold.</summary>
    private const int MostPrimitives = 65536;

    /// <summary>One mount this frame: its trees, and where it paints among the others.</summary>
    private readonly record struct Mount(HostResidentTree Host, SpineResidentTree Spine, bool[] Had, int Z, int Sequence, bool Shown);

    /// <summary>engine.canvas's <c>CanvasRunOrder</c> and <c>MaxCanvasRuns</c>: run k draws at order + 2k, the look after it at + 1.</summary>
    private const uint RunOrder = 100, MostRuns = 256;

    /// <summary>engine.canvas's <c>ItemAfterLook</c>: a row painted after a look stays out of the opaque pre-pass.</summary>
    private const uint AfterLook = 2;

    /// <summary>
    /// One run of the paint order between looks: its first slot in the placed list, how many it holds, and the entity of
    /// the row whose look paints over it (<see cref="NoLook"/> for the canvas look).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Run(uint First, uint Count, uint Look = NoLook, uint Unused = 0);

    private const uint NoLook = uint.MaxValue;

    private static readonly InboxId<Run> Runs = new("canvasRuns");

    /// <summary>
    /// One row drawn this frame: its mount, slot and item, its paint order key (z, mount, rank), whether its
    /// material's look draws it, and whether that look paints over its recording (<see cref="SpineLooks.OverRecording"/>).
    /// </summary>
    private readonly record struct Drawn(int Z, int Mount, int Rank, int Slot, CanvasItem Item, bool Look = false, bool Over = false);

    private SpineResidentTrees? _trees;
    private readonly ArchetypeQuery<ResidentGpu, SpineRows> _mountQuery = store.Query<ResidentGpu, SpineRows>();
    private readonly List<Mount> _mounts = [];
    private readonly List<Drawn> _drawn = [];
    private readonly List<Run> _runs = [];
    private readonly SpineLooks _looks = new(world, id => textures.TryGetValue(id, out Texture? t) ? world.Sampled(t) : 0u);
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
        _mounts.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Sequence.CompareTo(b.Sequence));

        _looks.Begin();
        int total = Collect();
        SendItems(total);
        foreach (Drawn drawn in _drawn)
            if (drawn.Look)
                _looks.Show(_mounts[drawn.Mount].Spine.EntityOf(drawn.Slot), drawn.Item.Material!);
        _looks.End();
        _trees.Flush(frame);

        IGpuBridge bridge = world.Bridge;
        paints.CopyTo(bridge.WriteInbox(SpineCanvasBridge.CanvasPaints, paints.Length));
        bridge.SetScalar("canvasPaintStride", (uint)UiPaint.Stride);
        bridge.SetScalar("canvasTreeCount", (uint)_trees.Count);
        bridge.SetScalar("canvasTotalPrims", (uint)total);
        uint glyphPages = glyphs()?.Layers is { } layers ? world.Sampled(layers, layers: true) : 0u;
        bridge.SetScalar("canvasGlyphAtlasIdx", glyphPages);
    }

    /// <summary>The rows the world draws, in paint order across the mounts, up to its lists' room; how many primitives they hold.</summary>
    private int Collect()
    {
        _drawn.Clear();
        for (int m = 0; m < _mounts.Count; m++)
        {
            Mount mount = _mounts[m];
            if (!mount.Shown)
                continue;

            int rank = 0;
            foreach (int slot in mount.Spine.Painted())
            {
                int z = mount.Spine.ZOf(slot);
                if (mount.Host.ItemAt(slot) is { Visible: true } item)
                    Sort(mount, new Drawn(Math.Clamp(mount.Z + z, -4096, 4096), m, rank, slot, item), z);
                rank++;
            }
        }

        _drawn.Sort(static (a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : a.Mount != b.Mount ? a.Mount.CompareTo(b.Mount) : a.Rank.CompareTo(b.Rank));
        int total = 0, kept = 0;
        for (int i = 0; i < _drawn.Count; i++)
        {
            Drawn drawn = _drawn[i];
            int count = drawn.Look && !drawn.Over ? 0 : drawn.Item.Primitives.Count;
            if (total + count > MostPrimitives)
                continue;
            _drawn[kept++] = drawn;
            total += count;
        }

        _drawn.RemoveRange(kept, _drawn.Count - kept);
        return total;
    }

    /// <summary>
    /// A shown row: drawn from its recording, drawn by its material's look, or left to the old path (one above the line
    /// whose material has no port yet is counted).
    /// </summary>
    private void Sort(Mount mount, Drawn drawn, int z)
    {
        if (!mount.Host.OnSpine(drawn.Slot, z))
        {
            if (z >= mount.Host.SpineFrom && ForeignPlace.OnlyMaterial(drawn.Item))
                _looks.Wait(drawn.Item.Material!);
        }
        else if (!mount.Host.IsLook(drawn.Slot))
        {
            if (drawn.Item.Primitives.Count > 0)
                _drawn.Add(drawn);
        }
        else if (!_looks.OverRecording(drawn.Item.Material!))
            _drawn.Add(drawn with { Look = true });
        else if (drawn.Item.Primitives.Count > 0)
            _drawn.Add(drawn with { Look = true, Over = true });
    }

    /// <summary>
    /// The frame's recordings and items in paint order, cut into runs at each look (Docs/xslang/spine.md §8.6): run k's
    /// primitives draw at <see cref="RunOrder"/> + 2k and the look after it at + 1, and every row after the first look
    /// stays out of the opaque pre-pass, which would otherwise paint it under the look.
    /// </summary>
    private void SendItems(int total)
    {
        FindGone();
        IGpuBridge bridge = world.Bridge;
        Span<GpuPrimitive> pool = MemoryMarshal.Cast<SpineCanvasDrawn, GpuPrimitive>(bridge.WriteInbox(SpineCanvasBridge.CanvasPoolIn, total));
        Span<SpineCanvasItemRow> rows = bridge.WriteInbox(SpineCanvasBridge.CanvasItems, _drawn.Count + _gone.Count);
        _runs.Clear();
        uint at = 0, chunk = 0, runFirst = 0;
        for (int i = 0; i < _drawn.Count; i++)
        {
            Drawn drawn = _drawn[i];
            CanvasItem item = drawn.Item;
            Mount mount = _mounts[drawn.Mount];
            if (drawn is { Look: true, Over: false })
            {
                if (_runs.Count + 1 >= MostRuns)
                    throw new InvalidOperationException($"spine: more than {MostRuns - 1} looks in one frame (engine.canvas MaxCanvasRuns)");
                // Its item carries its own place and tint, no primitives, its draw order, and its first primitive's
                // colour (a theme role the GPU resolves), which colours its look as it coloured the old stack's.
                GpuPrimitive first = default;
                if (item.Primitives.Count > 0)
                    item.Primitives[0].Write(ref first, NoTexture);
                else
                    first.C0a = first.C0b = 0x3C003C00u;
                rows[i] = Row(mount, drawn.Slot, item, 0, (uint)total, chunk) with
                {
                    PoolCount = 0, OutFirst = RunOrder + 2u * (uint)_runs.Count + 1u, DepthBase = first.C0a, OpaqueFirst = first.C0b,
                };
                _runs.Add(new Run(runFirst, at - runFirst));
                runFirst = at;
                continue;
            }

            // A look over its recording: the run so far ends, and its primitives are a run of their own that it paints.
            if (drawn.Over)
            {
                if (_runs.Count + 2 >= MostRuns)
                    throw new InvalidOperationException($"spine: more than {MostRuns - 1} runs in one frame (engine.canvas MaxCanvasRuns)");
                _runs.Add(new Run(runFirst, at - runFirst));
                runFirst = at;
            }

            int count = item.Primitives.Count;
            for (int k = 0; k < count; k++)
            {
                Primitive p = item.Primitives[k];
                p.Write(ref pool[(int)at + k], TextureOf(p.Texture));
            }

            rows[i] = Row(mount, drawn.Slot, item, at, (uint)total, chunk);
            if (_runs.Count > 0)
                rows[i].ItemClips |= AfterLook;
            at += (uint)count;
            chunk += ((uint)count + 63u) / 64u;
            if (drawn.Over)
            {
                _runs.Add(new Run(runFirst, at - runFirst, mount.Spine.EntityOf(drawn.Slot)));
                runFirst = at;
            }
        }

        _runs.Add(new Run(runFirst, at - runFirst));
        CollectionsMarshal.AsSpan(_runs).CopyTo(bridge.WriteInbox(Runs, _runs.Count));

        for (int i = 0; i < _gone.Count; i++)
            rows[_drawn.Count + i] = new SpineCanvasItemRow
            {
                Entity = _mounts[_gone[i].Mount].Spine.EntityOf(_gone[i].Slot), Flags = SpineCanvasItemRow.Gone,
            };

        bridge.SetScalar("canvasChunks", chunk);
    }

    /// <summary>Each mount's rows that carried a <c>CanvasItem</c> and no longer do; what each carries now becomes what it had.</summary>
    private void FindGone()
    {
        _gone.Clear();
        for (int m = 0; m < _mounts.Count; m++)
        {
            (_, SpineResidentTree spine, bool[] had, _, _, _) = _mounts[m];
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

    private static SpineCanvasItemRow Row(Mount mount, int slot, CanvasItem item, uint at, uint total, uint chunk)
    {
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
            ItemClips = item is { Clip: true, UseCustomRect: true } ? 1u : 0u,
            TakesInput = mount.Host.Rows.Get(ResidentColumns.TakesInput, slot, 0u),
            Theme = paint.Theme,
            State = paint.State,
            HoverAtBits = BitConverter.SingleToUInt32Bits(paint.HoverAt),
            PressAtBits = BitConverter.SingleToUInt32Bits(paint.PressAt),
            DrawnBox = mount.Host.Rows.Get(ResidentColumns.DrawnBoxes, slot, Vector4.Zero),
            OutFirst = at,
            DepthBase = at,
            OpaqueFirst = total - 1u - at,
            ChunkFirst = chunk,
        };
    }

    /// <summary>A primitive's texture as the world reads it: a glyph page's layer, a bindless index, or none.</summary>
    private uint TextureOf(ulong id)
    {
        if (id == 0)
            return NoTexture;
        if (glyphs()?.LayerOf(id, out int layer) == true)
            return GlyphLayer | (uint)layer;
        if (!textures.TryGetValue(id, out Texture? texture))
            return NoTexture;
        uint index = world.Sampled(texture);
        return index == 0u ? NoTexture : index;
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
                new Vector4(c.X, c.Y, c.X + c.W, c.Y + c.H));
            mounts.Add(new Mount(gpu.Tree, rows.Tree, rows.Had, gpu.Z, gpu.Sequence, shown));
        }
    }
}
