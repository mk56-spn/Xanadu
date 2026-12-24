using System;
using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using XSlang.Compiler;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// What a new plan keeps of the world it replaces (Docs/xslang/spine.md §12.3), copied on the GPU on its first frame,
/// after its init and its uploads. When the two worlds are laid out alike (<see cref="SameWorld"/>: the same caps, the
/// same components with the same fields at the same offsets, the same tags), the archetype storage and the meta's
/// counters are copied across, so every entity carries on with its values; queries start over (init cleared them) and
/// find the carried archetypes on their first update. Otherwise the carry pass (<see cref="SpineCarryCodegen"/>) makes
/// every entity again in the new layout, its fields carried by name. Every list and <c>pool Buffer</c> of the same name
/// and row type keeps its rows, which is what a system's <c>once</c> state lives in. Kept surfaces (multi-frame and
/// History, both halves) with the same name, format and declaration are copied too, with History parity; others start
/// clear. Transient one-frame surfaces start clear on their next pass anyway and are not carried.
/// </summary>
internal sealed class SpineCarry(SpineWorldShape source, ISpineState pools, IDisposable? owner) : IDisposable
{
    /// <summary>The old world's runner, retired once the frame reading it finishes on the GPU; none for a snapshot.</summary>
    public IDisposable? Owner { get; } = owner;

    /// <summary>The <c>pool Buffer</c>s the new plan filled from a file that changed: theirs to keep, not the old world's.</summary>
    public IReadOnlySet<string> Filled { get; set; } = new HashSet<string>();

    private bool _disposed;

    /// <summary>The world meta's counters after the error words (not the pool's capacity word: the new world sets its own).</summary>
    private const uint CounterBytes = 4 * SpineWorldLayout.CounterWords;

    public SpineWorldShape Source { get; private set; } = source;

    /// <summary>Where the old world is.</summary>
    public ISpineState State => pools;

    /// <summary>The old world's tags and systems' lists go by the names <paramref name="next"/> gives them (<see cref="SpinePlan.Renamed"/>).</summary>
    public void Follow(SpinePlan next)
    {
        if (next.Renamed.Count > 0)
            Source = Source.Renamed(next.Renamed);
    }

    private Buffer? _table;
    private TransferBuffer? _tableBytes;

    /// <summary>What <paramref name="next"/> keeps of this world, said for the status bar.</summary>
    public string Describe(SpinePlan next)
    {
        string status = SpineWorldShape.SameWorld(Source, next) ? "world kept" : "components changed: world carried by name";
        string[] empty = [.. next.Lists.Where(l => Source.Lists.Any(was => Retyped(was.Name, was.Type, was.Stride, l.Name, l.Type, l.Stride))).Select(l => l.Shown),
            .. next.Buffers.Where(b => b.File is null && b.Asset is null).SelectMany(b => Source.Buffers.Select(was => SpineBufferMatch.Lost(was, b))).OfType<string>()];
        if (empty.Length > 0)
            status += $"; started empty, its row type changed: {string.Join(", ", empty)}";
        return SurfacesStartClear(next) is { } clear ? $"{status}; surfaces started clear: {clear}" : status;
    }

    /// <summary>Whether a list or pool is there in both worlds with rows of another type, so its rows can't be kept.</summary>
    private static bool Retyped(string was, string wasType, int wasStride, string name, string type, int stride) =>
        was == name && (wasType != type || wasStride != stride);

    /// <summary>The kept surface pools of <paramref name="next"/> this carry cannot restore (they start clear), or null when all are restored.</summary>
    public string? SurfacesStartClear(SpinePlan next, SpinePools? to = null)
    {
        List<string> clear = [];
        foreach (SpineSurfacePool sp in next.SurfacePools)
        {
            SpineBackupSurface target = SpineSurfaceMatch.Of(sp);
            if (!target.Kept)
                continue;
            SpineBackupSurface? source = FindSurface(target);
            Texture?[]? slots = source is null ? null : pools.SurfaceSlots(source.Name);
            if (source is null || slots is not { } from || !SlotsFit(from, target, to?.SurfaceSlots(sp.Name)))
                clear.Add(sp.Name);
        }
        return clear.Count == 0 ? null : string.Join(", ", clear);
    }

    /// <summary>Whether a source pool's textures can be copied into the target's (its resolved size when drawn, else the plan's).</summary>
    private static bool SlotsFit(Texture?[] from, SpineBackupSurface target, Texture?[]? to)
    {
        if (from.Length != target.Slots || from.Any(texture => texture is null) || to is not null && to.Length != from.Length)
            return false;
        if (to is not null && to.All(texture => texture is not null))
            return from.Zip(to).All(pair => SpineSurfaceMatch.CanCopy(pair.First!, pair.Second!));
        return from.All(texture => SpineSurfaceMatch.MatchesPlan(texture!, target));
    }

    /// <summary>Sets the new world's History parity from this carry's source for each History pool the carry can restore.</summary>
    public void ApplyHistory(SpinePlan next, SpinePools to)
    {
        foreach (SpineSurfacePool sp in next.SurfacePools)
        {
            if (!sp.History)
                continue;
            SpineBackupSurface target = SpineSurfaceMatch.Of(sp);
            if (FindSurface(target) is { History: true } source)
                to.SetHistoryFlipped(sp.Name, pools.HistoryFlipped(source.Name));
        }
    }

    private SpineBackupSurface? FindSurface(SpineBackupSurface target)
    {
        foreach (SpineBackupSurface source in Source.Surfaces)
            if (SpineSurfaceMatch.Compatible(source, target))
                return source;
        return null;
    }

    /// <summary>
    /// The carry pass's table for <paramref name="next"/>: the address map for a world copied whole when both plans have a
    /// <c>DynamicMesh</c>, the full carry table when their layouts differ; null when neither is needed. Uploaded by
    /// <see cref="Record"/>.
    /// </summary>
    public Buffer? Table(GraphicsDevice device, SpinePlan next, SpinePools to)
    {
        bool same = SpineWorldShape.SameWorld(Source, next);
        bool dynamic = HasDynamic(Source.Components) && HasDynamic(next.Components);
        if (same && !dynamic)
            return null;
        if (_table is not null)
            return _table;
        IReadOnlyList<SpineCarryCodegen.Mapped> map = Map(next, to);
        uint[] words = same
            ? SpineCarryCodegen.Table(Source.World, Source.Components, Source.Tags, Source.Prefabs, next, default, map, rebaseOnly: true)
            : SpineCarryCodegen.Table(Source.World, Source.Components, Source.Tags, Source.Prefabs, next, new SpineCarryCodegen.From(DeviceLayer.Address(pools.World),
                DeviceLayer.Address(pools.WorldMeta), DeviceLayer.Address(pools.Entities), DeviceLayer.Address(pools.Archetypes), Ids), map);
        uint bytes = (uint)(4 * words.Length);
        _table = SpineAlloc.Buffer(device, "spine:carry-table", "the carry pass's table", bytes, BufferUsageFlags.ComputeStorageRead);
        _tableBytes = SpineAlloc.Transfer(device, "spine:carry-table-upload", "the carry pass's table upload", TransferBufferUsage.Upload, bytes);
        words.AsSpan().CopyTo(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(_tableBytes.Map<byte>(cycle: false)));
        _tableBytes.Unmap();
        return _table;
    }

    /// <summary>
    /// Records the copies into <paramref name="to"/>'s buffers, and the carry pass's table when it runs; returns the old
    /// ids the carry pass runs over (0: the world was copied whole). The old world goes once <see cref="Release"/> is
    /// called after the carry pass (the device frees it once this frame is done).
    /// </summary>
    public int Record(CommandBuffer cmd, SpinePlan next, SpinePools to)
    {
        CopyPass copy = cmd.BeginCopyPass();
        if (_table is { } table && _tableBytes is { } bytes)
            copy.UploadToBuffer(new TransferBufferLocation { TransferBuffer = bytes.Handle, Offset = 0 },
                new BufferRegion { Buffer = table.Handle, Offset = 0, Size = table.Size }, cycle: false);
        if (SpineWorldShape.SameWorld(Source, next))
        {
            SpineWorldLayout w = next.World;
            Copy(copy, pools.World, to.World, 0, w.QueryState);
            Copy(copy, pools.World, to.World, w.Pool, long.MaxValue);
            SpineWorldTables.CopyEntities(copy, pools.Entities, to.Entities);
            Copy(copy, pools.Archetypes, to.Archetypes, 0, long.MaxValue);
            Copy(copy, pools.WorldMeta, to.WorldMeta, 4 * SpineWorldLayout.ErrorWords, CounterBytes);
            // A relation's rows name their owners by id: they hold only where the ids do, a world copied whole.
            foreach (SpineRelationSlot rel in next.Relations)
                if (Source.Relations.Any(r => r.Name == rel.Name && r.KeyType == rel.KeyType && r.Stride == rel.Stride))
                    Copy(copy, pools.RelationRows(rel.Name), to.RelationRows(rel.Name), 0, long.MaxValue);
        }
        for (int i = 0; i < next.Lists.Count; i++)
            if (Index(Source.Lists, next.Lists[i], (a, b) => a.Name == b.Name && a.Type == b.Type && a.Stride == b.Stride) is var from and >= 0)
                Copy(copy, pools.ListBuffer(from), to.ListBuffer(i), 0, long.MaxValue);
        foreach (SpineBufferSlot slot in next.Buffers)
        {
            if (SpineBufferMatch.Source(Source.Buffers, slot, next.Buffers, Filled) is not { } was)
                continue;
            if (SpineBufferMatch.Whole(was, slot))
                CopySlots(copy, was, pools.BufferOf(slot.Name), slot, to.BufferOf(slot.Name));
            else if (pools.BufferOf(slot.Name) is { } old && to.BufferOf(slot.Name) is { } now)
                foreach ((SpineFieldSlot at, SpineFieldSlot into) in SpineBufferMatch.Fields(was, slot))
                    copy.CopyBufferToBuffer(new BufferLocation { Buffer = old.Handle, Offset = (uint)at.Offset },
                        new BufferLocation { Buffer = now.Handle, Offset = (uint)into.Offset }, (uint)at.Size, cycle: false);
        }
        List<string> clear = [];
        foreach (SpineSurfacePool sp in next.SurfacePools)
        {
            SpineBackupSurface target = SpineSurfaceMatch.Of(sp);
            if (!target.Kept)
                continue;
            SpineBackupSurface? source = FindSurface(target);
            Texture?[]? fromSlots = source is null ? null : pools.SurfaceSlots(source.Name);
            Texture?[]? toSlots = to.SurfaceSlots(sp.Name);
            if (fromSlots is null || toSlots is null || !CanCopyAll(fromSlots, toSlots))
            {
                clear.Add(sp.Name);
                continue;
            }
            for (int i = 0; i < fromSlots.Length; i++)
                SpineSurfaceMatch.CopyTexture(copy, fromSlots[i]!, toSlots[i]!);
        }
        cmd.EndCopyPass(copy);
        foreach (string name in clear)
            ClearSurface(cmd, to.SurfaceSlots(name));
        return _table is null ? 0 : Ids;
    }

    private int Ids => SpineWorldTables.IdsIn(pools.Entities);

    /// <summary>A <c>pool Buffer</c>'s rows, each slot's: either world may have grown them, so a slot starts elsewhere in the other.</summary>
    private static void CopySlots(CopyPass copy, SpineBufferSlot was, Buffer? from, SpineBufferSlot now, Buffer? to)
    {
        if (from is null || to is null)
            return;
        uint old = (uint)(SpineBuffers.RowsIn(was, from.Size) * was.Stride), into = (uint)(SpineBuffers.RowsIn(now, to.Size) * now.Stride);
        for (uint s = 0; s < Math.Min(Math.Max(was.Count, 1), Math.Max(now.Count, 1)); s++)
            if (Math.Min(old, into) is > 0 and var bytes)
                copy.CopyBufferToBuffer(new BufferLocation { Buffer = from.Handle, Offset = s * old }, new BufferLocation { Buffer = to.Handle, Offset = s * into }, bytes, cycle: false);
    }

    private static bool CanCopyAll(Texture?[] from, Texture?[] to)
    {
        if (from.Length == 0 || from.Length != to.Length)
            return false;
        for (int i = 0; i < from.Length; i++)
            if (from[i] is not { } source || to[i] is not { } target || !SpineSurfaceMatch.CanCopy(source, target))
                return false;
        return true;
    }

    /// <summary>Clears a surface pool's textures that start over (a plane of zero texels, as a new world's kept surfaces get).</summary>
    private static void ClearSurface(CommandBuffer cmd, Texture?[]? slots)
    {
        if (slots is null)
            return;
        foreach (Texture? slot in slots)
        {
            if (slot is not { } texture)
                continue;
            for (uint level = 0; level < texture.LevelCount; level++)
            {
                RenderPass pass = cmd.BeginRenderPass(new ColorTargetInfo
                {
                    Texture = texture.Handle,
                    MipLevel = level,
                    LoadOp = LoadOp.Clear,
                    StoreOp = StoreOp.Store,
                    ClearColor = new MoonWorks.Graphics.Color(0, 0, 0, 0),
                });
                cmd.EndRenderPass(pass);
            }
        }
    }

    /// <summary>Detaches the carry table from <paramref name="to"/>; dispose only after the frame reading it finishes on the GPU.</summary>
    public void Detach(SpinePools to) => to.CarryTable = null;

    /// <summary>
    /// Copies a whole world buffer into another of the same layout (or a grown one: the heap pool is last, so every region's
    /// offset is the same): the copy a same-layout carry makes of the archetype storage, reused when the pool grows.
    /// </summary>
    public static void CopyWorldWhole(CopyPass copy, Buffer from, Buffer to) =>
        Copy(copy, from, to, 0, long.MaxValue);

    /// <summary>Frees the carry table and the old world's runner once no command buffer in flight reads them.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _table?.Dispose();
        _tableBytes?.Dispose();
        Owner?.Dispose();
    }

    private static bool HasDynamic(IReadOnlyList<SpineComponentSlot> components) => components.Any(c => c.Name == DynamicMesh.Name);

    /// <summary>
    /// Every carried list and <c>pool Buffer</c>'s old address and size, with the new plan's buffer it becomes; buffers
    /// refilled from a changed file are not carried, so a mesh into one is cleared.
    /// </summary>
    private List<SpineCarryCodegen.Mapped> Map(SpinePlan next, SpinePools to)
    {
        var map = new List<SpineCarryCodegen.Mapped>();
        void Add(ulong old, long size, Buffer? into)
        {
            if (old == 0UL || size <= 0 || into is null)
                return;
            ulong now = DeviceLayer.Address(into);
            if (now != 0UL)
                map.Add(new SpineCarryCodegen.Mapped(old, (ulong)size, now));
        }
        for (int i = 0; i < next.Lists.Count; i++)
            if (Index(Source.Lists, next.Lists[i], (a, b) => a.Name == b.Name && a.Type == b.Type && a.Stride == b.Stride) is var from and >= 0)
                Add(pools.ListAddress(from), pools.ListBuffer(from).Size, to.ListBuffer(i));
        foreach (SpineBufferSlot slot in next.Buffers)
            if (!Filled.Contains(slot.Name)
                && Source.Buffers.FirstOrDefault(b => SpineBufferMatch.Whole(b, slot)) is { } was
                && pools.BufferOf(was.Name) is { } buffer)
                Add(pools.BufferAddress(was.Name), buffer.Size, to.BufferOf(slot.Name));
        return map;
    }

    private static int Index<T>(IReadOnlyList<T> list, T like, Func<T, T, bool> same)
    {
        for (int i = 0; i < list.Count; i++)
            if (same(list[i], like))
                return i;
        return -1;
    }

    private static void Copy(CopyPass copy, Buffer? from, Buffer? to, long offset, long bytes)
    {
        if (from is null || to is null)
            return;
        bytes = Math.Min(bytes, Math.Min(from.Size, to.Size) - offset);
        if (bytes > 0)
            copy.CopyBufferToBuffer(new BufferLocation { Buffer = from.Handle, Offset = (uint)offset },
                new BufferLocation { Buffer = to.Handle, Offset = (uint)offset }, (uint)bytes, cycle: false);
    }
}
