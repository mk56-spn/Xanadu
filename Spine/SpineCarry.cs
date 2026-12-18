using System;
using System.Collections.Generic;
using System.Linq;
using MoonWorks.Graphics;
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
/// and row type keeps its rows, which is what a system's <c>once</c> state lives in. Surfaces and History start over.
/// </summary>
internal sealed class SpineCarry(SpinePlan plan, ISpineState pools, IDisposable? owner) : IDisposable
{
    /// <summary>The old world's runner, retired once the frame reading it finishes on the GPU; none for a snapshot.</summary>
    public IDisposable? Owner { get; } = owner;

    /// <summary>The <c>pool Buffer</c>s the new plan filled from a file that changed: theirs to keep, not the old world's.</summary>
    public IReadOnlySet<string> Filled { get; set; } = new HashSet<string>();

    private bool _disposed;

    /// <summary>The world meta's counters after the error words (not the pool's capacity word: the new world sets its own).</summary>
    private const uint CounterBytes = 4 * SpineWorldLayout.CounterWords;

    public SpinePlan Plan { get; } = plan;

    private Buffer? _table;
    private TransferBuffer? _tableBytes;

    /// <summary>What <paramref name="next"/> keeps of this world, said for the status bar.</summary>
    public string Says(SpinePlan next) => SameWorld(Plan, next) ? "world kept" : "components changed: world carried by name";

    /// <summary>The heap pool capacity a new world needs to hold this one whole (0 when carried by name).</summary>
    public long CarriedPoolBytes(SpinePlan next) => SameWorld(Plan, next) ? pools.PoolBytes : 0;

    /// <summary>
    /// The carry pass's table for <paramref name="next"/>: the address map for a world copied whole when both plans have a
    /// <c>DynamicMesh</c>, the full carry table when their layouts differ; null when neither is needed. Uploaded by
    /// <see cref="Record"/>.
    /// </summary>
    public Buffer? Table(GraphicsDevice device, SpinePlan next, SpinePools to)
    {
        bool same = SameWorld(Plan, next);
        bool dynamic = HasDynamic(Plan) && HasDynamic(next);
        if (same && !dynamic)
            return null;
        if (_table is not null)
            return _table;
        IReadOnlyList<SpineCarryCodegen.Mapped> map = Map(next, to);
        uint[] words = same
            ? SpineCarryCodegen.Table(Plan, next, 0ul, 0ul, map, rebaseOnly: true)
            : SpineCarryCodegen.Table(Plan, next, DeviceLayer.Address(pools.World), DeviceLayer.Address(pools.WorldMeta), map);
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
        if (SameWorld(Plan, next))
        {
            SpineWorldLayout w = next.World;
            Copy(copy, pools.World, to.World, 0, w.QueryState);
            Copy(copy, pools.World, to.World, w.Pool, long.MaxValue);
            Copy(copy, pools.WorldMeta, to.WorldMeta, 4 * SpineWorldLayout.ErrorWords, CounterBytes);
            // A relation's rows name their owners by id: they hold only where the ids do, a world copied whole.
            foreach (SpineRelationSlot rel in next.Relations)
                if (Plan.Relations.Any(r => r.Name == rel.Name && r.KeyType == rel.KeyType && r.Stride == rel.Stride && r.Capacity == rel.Capacity))
                    Copy(copy, pools.RelationRows(rel.Name), to.RelationRows(rel.Name), 0, long.MaxValue);
        }
        for (int i = 0; i < next.Lists.Count; i++)
            if (Index(Plan.Lists, next.Lists[i], (a, b) => a.Name == b.Name && a.Type == b.Type && a.Stride == b.Stride) is var from and >= 0)
                Copy(copy, pools.ListBuffer(from), to.ListBuffer(i), 0, long.MaxValue);
        foreach (SpineBufferSlot slot in next.Buffers)
            if (!Filled.Contains(slot.Name) && Plan.Buffers.FirstOrDefault(b => b.Name == slot.Name && b.Type == slot.Type && b.Stride == slot.Stride) is not null)
                Copy(copy, pools.BufferOf(slot.Name), to.BufferOf(slot.Name), 0, long.MaxValue);
        cmd.EndCopyPass(copy);
        return _table is null ? 0 : Plan.World.Ids;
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

    private static bool HasDynamic(SpinePlan plan) => plan.Components.Any(c => c.Name == DynamicMesh.Name);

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
            if (Index(Plan.Lists, next.Lists[i], (a, b) => a.Name == b.Name && a.Type == b.Type && a.Stride == b.Stride) is var from and >= 0)
                Add(pools.ListAddress(from), pools.ListBuffer(from).Size, to.ListBuffer(i));
        foreach (SpineBufferSlot slot in next.Buffers)
            if (!Filled.Contains(slot.Name)
                && Plan.Buffers.FirstOrDefault(b => b.Name == slot.Name && b.Type == slot.Type && b.Stride == slot.Stride) is { } was
                && pools.BufferOf(was.Name) is { } buffer)
                Add(pools.BufferAddress(was.Name), buffer.Size, to.BufferOf(slot.Name));
        return map;
    }

    /// <summary>Whether two plans lay their worlds out alike, so one's archetype storage reads right as the other's.</summary>
    public static bool SameWorld(SpinePlan a, SpinePlan b) =>
        a.World == b.World && a.Components.Count == b.Components.Count && a.Tags.Count == b.Tags.Count
        && a.Components.Zip(b.Components).All(p => p.First.Name == p.Second.Name && p.First.Kind == p.Second.Kind
            && p.First.Stride == p.Second.Stride && p.First.Fields.Count == p.Second.Fields.Count
            && p.First.Fields.All(f => p.Second.Fields.TryGetValue(f.Key, out SpineFieldSlot g) && g == f.Value))
        && a.Tags.Zip(b.Tags).All(p => p.First.Name == p.Second.Name && p.First.Kind == p.Second.Kind);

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
