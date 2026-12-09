using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Rendering.Text;
using Xanadu.Spine;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;
using Color = Xanadu.Core.Maths.Color;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// Stage 1 of the switch (Docs/xslang/spine.md §8.6): the first UI mount's tree is kept twice, as the host's and as
/// rows in the host's GPU world (<see cref="ResidentTee"/>), and the layers at <see cref="UiLayers.OnSpine"/> and
/// above draw there. Each frame it sends those rows' recordings into <c>canvasPoolIn</c> and their <c>CanvasItem</c>s,
/// all of them to begin with, with where each lands in the frame's lists.
/// </summary>
internal sealed class SpineUi(ISpineWorld world, Dictionary<ulong, Texture> textures, Func<TextAtlas?> glyphs)
{
    private const uint NoTexture = 0xFFFF, GlyphLayer = 0x8000;

    /// <summary>engine.canvas's <c>MaxCanvasPrims</c>: the most primitives its lists hold.</summary>
    private const int MostPrimitives = 65536;

    private HostResidentTree? _host;

    /// <summary>The rows in the world, one tree for the world's life: a mount that comes after one went takes up its rows.</summary>
    private SpineResidentTree? _spine;
    private long _drawnFrame = -1;
    private readonly List<(int Slot, CanvasItem Item)> _drawn = [];

    /// <summary>Slots whose row carries a <c>CanvasItem</c> now, and did after the last frame.</summary>
    private bool[] _has = [], _had = [];
    private readonly List<int> _gone = [];

    /// <summary>A new tree's face: a tee onto the GPU world for the first one while the world is up, else the tree itself.</summary>
    public IResidentTree Face(HostResidentTree tree)
    {
        if (_host is not null || !world.Active)
            return tree;

        _host = tree;
        _spine ??= new SpineResidentTree(world.Bridge);
        _spine.Watch(tree.Rows.Hidden);
        tree.SpineFrom = UiLayers.OnSpine;
        return new ResidentTee(tree, _spine);
    }

    /// <summary>
    /// Its mount went: every row is given back, and leaves the world with the next flush unless the next mount takes
    /// its slot first (a despawn and a row for one entity never go up in the same frame).
    /// </summary>
    public void Dropped(HostResidentTree tree)
    {
        if (tree != _host || _spine is null)
            return;

        for (int slot = 0; slot < _spine.SlotCount; slot++)
            _spine.Remove(slot);
        _spine.Unwatch();
        _host = null;
    }

    /// <summary>The frame's rows, recordings, items and theme table, staged for the world's next frame.</summary>
    public void Send(long frame, Vector4[] paints)
    {
        if (_spine is null)
            return;
        if (_host is null)
        {
            _spine.FlushToBridge(frame);
            return;
        }

        ref ResidentGpu gpu = ref _host.Gpu.GetComponent<ResidentGpu>();
        bool shown = gpu.DrawnFrame != _drawnFrame;
        _drawnFrame = gpu.DrawnFrame;
        Transform2D t = gpu.Transform;
        Color m = gpu.Modulate;
        Rect c = gpu.Clip;
        _spine.SetMount(new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y), t.Origin, new Vector4(m.R, m.G, m.B, m.A),
            new Vector4(c.X, c.Y, c.X + c.W, c.Y + c.H));

        int total = Collect(shown);
        SendItems(total);
        _spine.FlushToBridge(frame);

        IGpuBridge bridge = world.Bridge;
        paints.CopyTo(bridge.WriteInbox(SpineCanvasBridge.CanvasPaints, paints.Length));
        bridge.SetScalar("canvasPaintStride", (uint)UiPaint.Stride);
        bridge.SetScalar("canvasTreeCount", _spine.TreeIndex + 1u);
        bridge.SetScalar("canvasTotalPrims", (uint)total);
        uint glyphPages = glyphs()?.Layers is { } layers ? world.Sampled(layers, layers: true) : 0u;
        bridge.SetScalar("canvasGlyphAtlasIdx", glyphPages);
    }

    /// <summary>The rows the world draws, in paint order, up to its lists' room; how many primitives they hold.</summary>
    private int Collect(bool shown)
    {
        _drawn.Clear();
        if (!shown)
            return 0;

        int total = 0;
        foreach (int slot in _spine!.Painted())
        {
            if (!_host!.OnSpine(slot, _spine.ZOf(slot)) || _host.ItemAt(slot) is not { Visible: true } item)
                continue;
            int count = item.Primitives.Count;
            if (count == 0 || total + count > MostPrimitives)
                continue;
            _drawn.Add((slot, item));
            total += count;
        }

        return total;
    }

    private void SendItems(int total)
    {
        IGpuBridge bridge = world.Bridge;
        Grow(_spine!.SlotCount);
        _has.AsSpan().Clear();
        Span<GpuPrimitive> pool = MemoryMarshal.Cast<SpineCanvasDrawn, GpuPrimitive>(bridge.WriteInbox(SpineCanvasBridge.CanvasPoolIn, total));
        foreach ((int slot, _) in _drawn)
            _has[slot] = true;

        _gone.Clear();
        for (int slot = 0; slot < _had.Length; slot++)
            if (_had[slot] && !_has[slot] && _spine.IsAlive(slot))
                _gone.Add(slot);

        Span<SpineCanvasItemRow> rows = bridge.WriteInbox(SpineCanvasBridge.CanvasItems, _drawn.Count + _gone.Count);
        uint at = 0, chunk = 0;
        for (int i = 0; i < _drawn.Count; i++)
        {
            (int slot, CanvasItem item) = _drawn[i];
            int count = item.Primitives.Count;
            for (int k = 0; k < count; k++)
            {
                Primitive p = item.Primitives[k];
                p.Write(ref pool[(int)at + k], TextureOf(p.Texture));
            }

            rows[i] = Row(slot, item, at, (uint)total, chunk);
            at += (uint)count;
            chunk += ((uint)count + 63u) / 64u;
        }

        for (int i = 0; i < _gone.Count; i++)
            rows[_drawn.Count + i] = new SpineCanvasItemRow { Entity = _spine.EntityOf(_gone[i]), Flags = SpineCanvasItemRow.Gone };

        bridge.SetScalar("canvasChunks", chunk);
        (_had, _has) = (_has, _had);
    }

    private SpineCanvasItemRow Row(int slot, CanvasItem item, uint at, uint total, uint chunk)
    {
        Transform2D t = item.Transform;
        Color tint = item.Modulate * item.SelfModulate;
        ResidentPaint paint = _spine!.PaintOf(slot);
        Rect2 cut = item.CustomRect;
        return new SpineCanvasItemRow
        {
            Entity = _spine.EntityOf(slot),
            Basis = new Vector4(t.X.X, t.X.Y, t.Y.X, t.Y.Y),
            Origin = new Vector4(t.Origin.X, t.Origin.Y, 0f, 0f),
            Tint = new Vector4(tint.R, tint.G, tint.B, tint.A),
            Clip = new Vector4(cut.Position.X, cut.Position.Y, cut.End.X, cut.End.Y),
            PoolFirst = at,
            PoolCount = (uint)item.Primitives.Count,
            ItemClips = item is { Clip: true, UseCustomRect: true } ? 1u : 0u,
            TakesInput = _host!.Rows.Get(ResidentColumns.TakesInput, slot, 0u),
            Theme = paint.Theme,
            State = paint.State,
            HoverAtBits = BitConverter.SingleToUInt32Bits(paint.HoverAt),
            PressAtBits = BitConverter.SingleToUInt32Bits(paint.PressAt),
            DrawnBox = _host.Rows.Get(ResidentColumns.DrawnBoxes, slot, Vector4.Zero),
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

    private void Grow(int size)
    {
        if (_has.Length >= size)
            return;
        Array.Resize(ref _has, Math.Max(size, _has.Length * 2));
        Array.Resize(ref _had, _has.Length);
    }
}
