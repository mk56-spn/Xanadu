using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Rendering.Text;
using Xanadu.Spine;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Kept;

/// <summary>
/// What the host's GPU world keeps of each UI row's drawing (Docs/xslang/spine.md §8.6): its recording, in a range of
/// <c>engine.canvas</c>'s <c>recordings</c> that stays while it does, and its <c>CanvasItem</c>. Each goes up only when
/// it changed: a recording when its item is new, redrawn or reads a texture whose index moved; an item row when any of
/// its fields did. Ranges are handed out from the start of the list; when it fills, a new round starts from the start
/// again and every row drawn goes up once more. A new plan starts an empty world, so everything goes up again too.
/// </summary>
internal sealed class SpineRecordings(ISpineWorld world, Dictionary<ulong, Texture> textures, Func<TextAtlas?> glyphs)
{
    private const uint NoTexture = 0xFFFF, GlyphLayer = 0x8000;

    /// <summary>engine.canvas's <c>CanvasRecordings</c>: the primitives its kept recordings hold.</summary>
    public const int Room = 1 << 17;

    private static readonly InboxId<uint> PoolAt = new("canvasPoolAt");

    /// <summary>One row's kept drawing: its recording's range, and the item row last sent.</summary>
    private struct Kept
    {
        public CanvasItem? Item;
        public int Version, Home, Capacity, Round;
        public List<(ulong Id, uint Index)>? Textures;
        public SpineCanvasItemRow Row;
        public uint Generation;
        public bool RowSent;
    }

    private Kept[] _kept = new Kept[4 * SpineResidentTrees.TreeIds];
    private int _used, _round = 1, _loads = -1;
    private Texture? _glyphPages;
    private readonly List<GpuPrimitive> _changed = [];
    private readonly List<uint> _at = [];

    /// <summary>Starts a frame: a new plan, or a new glyph array, starts a new round with nothing kept.</summary>
    public void Begin()
    {
        _changed.Clear();
        _at.Clear();
        Texture? pages = glyphs()?.Layers;
        if (_loads == world.Loads && ReferenceEquals(pages, _glyphPages))
            return;
        bool reloaded = _loads != world.Loads;
        _loads = world.Loads;
        _glyphPages = pages;
        Restart();
        if (reloaded)
            for (int i = 0; i < _kept.Length; i++)
                _kept[i].RowSent = false;
    }

    /// <summary>A new round: every range is given back, and every recording drawn goes up again.</summary>
    public void Restart()
    {
        _round++;
        _used = 0;
        _changed.Clear();
        _at.Clear();
    }

    /// <summary>
    /// Where <paramref name="item"/>'s recording is kept for row <paramref name="entity"/>, sending it if it changed; -1
    /// when the list has no room left this round.
    /// </summary>
    public int Place(uint entity, CanvasItem item)
    {
        ref Kept k = ref Of(entity);
        bool moved = TexturesMoved(k.Textures);
        if (k.Round == _round && ReferenceEquals(k.Item, item) && k.Version == item.Version && !moved)
            return k.Home;

        int count = item.Primitives.Count;
        if (k.Round != _round || count > k.Capacity)
        {
            int capacity = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(count, 4));
            if (_used + capacity > Room)
                return -1;
            k.Home = _used;
            k.Capacity = capacity;
            k.Round = _round;
            _used += capacity;
        }

        k.Item = item;
        k.Version = item.Version;
        k.Textures?.Clear();
        for (int i = 0; i < count; i++)
        {
            Primitive p = item.Primitives[i];
            GpuPrimitive gpu = default;
            p.Write(ref gpu, TextureOf(p.Texture, ref k.Textures));
            _changed.Add(gpu);
            _at.Add((uint)(k.Home + i));
        }

        return k.Home;
    }

    /// <summary>Whether <paramref name="row"/> differs from what row <paramref name="entity"/> last sent; it is what it sent from now on.</summary>
    public bool RowChanged(uint entity, uint generation, in SpineCanvasItemRow row)
    {
        ref Kept k = ref Of(entity);
        SpineCanvasItemRow sent = k.Row;
        if (k.RowSent && k.Generation == generation &&
            MemoryMarshal.AsBytes(new ReadOnlySpan<SpineCanvasItemRow>(in sent)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<SpineCanvasItemRow>(in row))))
            return false;
        k.Row = row;
        k.Generation = generation;
        k.RowSent = true;
        return true;
    }

    /// <summary>Row <paramref name="entity"/>'s item left the world: the next one it draws goes up whole.</summary>
    public void Forget(uint entity) => Of(entity).RowSent = false;

    /// <summary>Stages the recordings that changed, each with where it is kept.</summary>
    public void Send(IGpuBridge bridge)
    {
        CollectionsMarshal.AsSpan(_changed).CopyTo(
            MemoryMarshal.Cast<SpineCanvasDrawn, GpuPrimitive>(bridge.WriteInbox(SpineCanvasBridge.CanvasPoolIn, _changed.Count)));
        CollectionsMarshal.AsSpan(_at).CopyTo(bridge.WriteInbox(PoolAt, _at.Count));
    }

    private ref Kept Of(uint entity)
    {
        if (entity >= _kept.Length)
            Array.Resize(ref _kept, (int)BitOperations.RoundUpToPowerOf2(entity + 1));
        return ref _kept[entity];
    }

    /// <summary>
    /// Asks again for every texture the recording reads (one is readied for sampling only for frames that ask), and
    /// whether any index moved, which sends the recording again.
    /// </summary>
    private bool TexturesMoved(List<(ulong Id, uint Index)>? used)
    {
        if (used is null)
            return false;
        bool moved = false;
        foreach ((ulong id, uint index) in used)
            moved |= Sampled(id) != index;
        return moved;
    }

    private uint Sampled(ulong id)
    {
        if (!textures.TryGetValue(id, out Texture? texture))
            return NoTexture;
        uint index = world.Sampled(texture);
        return index == 0u ? NoTexture : index;
    }

    /// <summary>A primitive's texture as the world reads it: a glyph page's layer, a bindless index (kept, to ask again), or none.</summary>
    private uint TextureOf(ulong id, ref List<(ulong Id, uint Index)>? used)
    {
        if (id == 0)
            return NoTexture;
        if (glyphs()?.LayerOf(id, out int layer) == true)
            return GlyphLayer | (uint)layer;
        uint index = Sampled(id);
        used ??= [];
        if (!used.Contains((id, index)))
            used.Add((id, index));
        return index;
    }
}
