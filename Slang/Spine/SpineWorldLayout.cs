using System;
using System.Collections.Generic;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>Which cap a world overflowed: the error word the GPU raises for it (Docs/xslang/spine.md §10.6).</summary>
public enum SpineWorldCap
{
    Ids,
    Archetypes,
    Pool,
    Commands,
    Changes,
    Values,
    QueryArchetypes,
    DeadTarget,
    Threads,
    FreeBlocks,
    Draws,
    Meshlets,
    Statements,
    Events,
    Relations,
    Index,
    Tree,
    Buffers,
}

/// <summary>
/// Where everything of a Spine world's archetype storage sits in its one device buffer,
/// mirroring Friflo's model: the node table (archetype, row, revision per id), the free-id stack, the archetype table
/// and its key hash, the command stream and its fold, and the heap pool every archetype's columns live in. Fixed per
/// plan: the caps come from the plan, the archetype record's size from its kind count. Offsets are bytes, 16-aligned.
/// </summary>
public sealed record SpineWorldLayout
{
    /// <summary>Words at the start of the world meta that count and report (<see cref="SpineWorldCap"/> errors first).</summary>
    public const int ErrorWords = 20;

    /// <summary>Counter words after the error words (SpineAbi's SpineWorldMeta; SpineWorldGauges and SpineInspector read them).</summary>
    public const int CounterWords = 16;

    /// <summary>The word holding the heap pool's current capacity (the plan's declared bytes at first; the runner grows it).</summary>
    public const int PoolBytesWord = ErrorWords + CounterWords;

    /// <summary>1 while a playback is kept for replay after the CPU grows the heap pool (SpinePlaybackCodegen).</summary>
    public const int PlaybackPendingWord = PoolBytesWord + 1;

    /// <summary>The recording step (its program index) the pending playback runs under, for event order.</summary>
    public const int PlaybackStepWord = PoolBytesWord + 2;

    /// <summary>The round the pending playback runs under.</summary>
    public const int PlaybackRoundWord = PoolBytesWord + 3;

    /// <summary>The most draws one stream took (a target's opaque or ordered quads), past the cap too (the draw sort keeps it).</summary>
    public const int DrawPeakWord = PoolBytesWord + 4;

    /// <summary>The most meshlets one look drew over one meshlet system, past the cap too (the draw sort keeps it).</summary>
    public const int MeshletPeakWord = PoolBytesWord + 5;

    /// <summary>Header words of the world meta: errors, counters, the pool's capacity, the pending playback's state and the draw peaks.</summary>
    public const int MetaHeaderWords = PoolBytesWord + 6;

    /// <summary>
    /// The <see cref="SpineWorldCap.DeadTarget"/> word packs what playback found: the entity id + 1 in its low
    /// <see cref="DeadIdBits"/> bits, <see cref="DeadDeleted"/> when the entity was deleted in the same playback (clear: it
    /// was never alive), and the recording step's index + 1 from <see cref="DeadStepShift"/> up (0: not a step).
    /// </summary>
    public const int DeadIdBits = 23;
    public const uint DeadDeleted = 1u << DeadIdBits;
    public const int DeadStepShift = 24;

    /// <summary>
    /// Most archetypes one query matches. A UI world makes hundreds (a tag a state, a tag a panel), and its nodes are one
    /// query; a thread searches only those matched, so room costs 8 bytes an archetype a query and no time.
    /// </summary>
    public const int QueryArchetypes = 1024;

    /// <summary>Power-of-two block classes of the heap pool's allocator, 2^0 .. 2^31 bytes.</summary>
    public const int BlockClasses = 32;

    /// <summary>
    /// Freed blocks each class can hold before the pool counts as full. The entity tree frees a small block per parent
    /// whose children move (§9.4e), so a UI despawned whole frees thousands of one class at once.
    /// </summary>
    public const int FreePerClass = 16384;

    /// <summary>Bytes at the start of the pool every absent component's <c>at&lt;T&gt;</c> points into: written, never read.</summary>
    public const int VoidBytes = 4096;

    /// <summary>An archetype's capacity starts at this and doubles (Friflo's <c>ArchetypeUtils.MinCapacity</c>).</summary>
    public const int MinCapacity = 512;

    /// <summary>
    /// The deepest the entity tree goes (Docs/xslang/spine.md §9.4e): every child a playback gives a parent walks up from
    /// that parent this far looking for itself (a cycle); a walk that doesn't reach the top raises the
    /// <see cref="SpineWorldCap.Tree"/> word with <see cref="TreeTooDeep"/>.
    /// </summary>
    public const int TreeDepth = 1024;

    /// <summary>The <see cref="SpineWorldCap.Tree"/> word: the child's id + 1 in its low <see cref="DeadIdBits"/> bits, and this when the tree grew past <see cref="TreeDepth"/> (clear: a cycle).</summary>
    public const uint TreeTooDeep = 1u << DeadIdBits;

    public SpineWorldLayout(int ids, int cpuIds, int components, int tags, int queries, int archetypes = 4096,
        int commands = 1 << 17, int valueBytes = 4 << 20, long poolBytes = 32L << 20)
    {
        Ids = ids;
        CpuIds = cpuIds;
        Components = components;
        Kinds = components + tags;
        if (Kinds > 256)
            throw new System.InvalidOperationException($"a Spine world holds 256 component and tag kinds; this plan has {Kinds} (a command keeps its kind in 8 bits)");
        KeyWords = Math.Max(1, (Kinds + 31) / 32);
        if (ids >= (1 << DeadIdBits))
            throw new System.InvalidOperationException($"a Spine world holds fewer than {1 << DeadIdBits} entity ids; this plan asks {ids} (the dead-target error keeps one in {DeadIdBits} bits)");
        Queries = Math.Max(1, queries);
        Archetypes = archetypes;
        Commands = commands;
        Changes = commands;
        TreeEntries = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(2 * commands));
        ValueBytes = valueBytes;
        PoolBytes = poolBytes;

        long at = 0;
        long Region(long bytes)
        {
            long start = at;
            at += (bytes + 15) & ~15L;
            return start;
        }

        Nodes = Region(12L * ids);
        FreeIds = Region(4L * ids);
        ChangeOf = Region(4L * ids);
        Archs = Region(4L * ArchWords * archetypes);
        ArchHash = Region(4L * 2 * archetypes);
        Fold = Region(16L * 2 * commands);
        ChangeRecords = Region(4L * ChangeWords * Changes);
        Misses = Region(4L * Changes);
        Holes = Region(4L * Changes);
        TouchedTargets = Region(4L * archetypes);
        TouchedSources = Region(4L * archetypes);
        TreeRows = Region(16L * ids);
        TreeEntryList = Region(16L * TreeEntries);
        TreeRewrites = Region(16L * TreeEntries);
        TreeDeletes = Region(4L * Changes);
        TreeMeta = Region(4L * TreeMetaWords);
        FreeBlocks = Region(4L * BlockClasses * (FreePerClass + 1));
        QueryState = Region(4L * QueryWords * Queries);
        Values = Region(valueBytes);
        Pool = Region(poolBytes);
        Bytes = at;
    }

    public int Ids { get; }
    public int CpuIds { get; }
    public int Components { get; }
    public int Kinds { get; }
    public int KeyWords { get; }
    public int Queries { get; }
    public int Archetypes { get; }
    public int Commands { get; }
    public int Changes { get; }
    public int ValueBytes { get; }
    public long PoolBytes { get; }

    /// <summary>
    /// The entity tree's playback entries a playback holds (a power of two, for its sort): every tree command makes at most
    /// two (a leave and an arrival), so twice the commands always fit.
    /// </summary>
    public int TreeEntries { get; }

    /// <summary>The entity tree's counters: tree commands claimed, entries, deleted members, rewrites, changes so far, sort size.</summary>
    public const int TreeMetaWords = 8;

    /// <summary>
    /// An archetype's words: count, capacity, block, row bytes, then playback's scratch (incoming, leaving, hole base,
    /// holes claimed, tail filled, old block, old capacity, flags), its key, and each component's byte offset per row of
    /// capacity inside the block (all ones when it lacks that component). The offsets have a word for every kind the
    /// key can hold, so a component more doesn't move the regions after the archetypes (every entry reads them:
    /// Docs/xslang/spine.md §9.6).
    /// </summary>
    public int ArchWords => 12 + KeyWords + 32 * KeyWords;

    /// <summary>A change record's words: entity, old archetype, flags, target, slot, source row, then its new key.</summary>
    public int ChangeWords => 6 + KeyWords;

    /// <summary>A query's words: archetypes seen, matched, rows, then the matched archetypes and their row prefix.</summary>
    public int QueryWords => 4 + QueryArchetypes + QueryArchetypes + 1;

    public long Nodes { get; }
    public long FreeIds { get; }
    public long ChangeOf { get; }
    public long Archs { get; }
    public long ArchHash { get; }
    public long Fold { get; }
    public long ChangeRecords { get; }
    public long Misses { get; }
    public long Holes { get; }
    public long TouchedTargets { get; }
    public long TouchedSources { get; }

    /// <summary>Each id's place in the entity tree: parent, index among its siblings, child count, its children's pool block.</summary>
    public long TreeRows { get; }
    public long TreeEntryList { get; }
    public long TreeRewrites { get; }
    public long TreeDeletes { get; }
    public long TreeMeta { get; }
    public long FreeBlocks { get; }
    public long QueryState { get; }
    public long Values { get; }
    public long Pool { get; }

    /// <summary>The command stream's own buffer (its own slot, so a step's SPIR-V shows whether it records).</summary>
    public long CommandBytes => 16L * Commands;

    /// <summary>The whole world buffer.</summary>
    public long Bytes { get; }

    /// <summary>
    /// The layout as Slang constants, for the runtime module: what the plan sizes as link constants
    /// (<see cref="SpineLink"/>; the counts only plan-wide passes read owned by the plan module), the rest written out.
    /// </summary>
    internal string Constants(SpineLink link)
    {
        var sb = new StringBuilder();
        void Linked(string name, long value, int owner = SpineLink.Runtime) => link.Uint(owner, name, value);
        void Linked64(string name, long value) => link.Uint64(SpineLink.Runtime, name, value);
        void Const(string name, long value) => sb.AppendLine($"static const uint {name} = {value}u;");
        Linked("SPINE_ENTITIES", Ids);
        Linked("SPINE_CPU_ENTITIES", CpuIds);
        Linked("SPINE_KINDS", Kinds, SpineLink.Plan);
        Linked("SPINE_COMPONENTS", Components, SpineLink.Plan);
        Linked("SPINE_KEY_WORDS", KeyWords);
        Linked("SPINE_ARCHS", Archetypes);
        Linked("SPINE_ARCH_WORDS", ArchWords);
        Linked("SPINE_HASH", 2L * Archetypes);
        Linked("SPINE_CMDS", Commands);
        Linked("SPINE_FOLD", 2L * Commands);
        Linked("SPINE_CHANGES", Changes);
        Linked("SPINE_CHANGE_WORDS", ChangeWords);
        Linked("SPINE_VALUE_BYTES", ValueBytes);
        Const("SPINE_QUERY_WORDS", QueryWords);
        Linked("SPINE_QUERIES", Queries, SpineLink.Plan);
        Const("SPINE_QUERY_ARCHS", QueryArchetypes);
        Const("SPINE_FREE_PER_CLASS", FreePerClass);
        Const("SPINE_MIN_CAPACITY", MinCapacity);
        Const("SPINE_VOID_BYTES", VoidBytes);
        Linked64("SPINE_POOL_BYTES", PoolBytes);
        Linked("SPINE_TREE_ENTRIES", TreeEntries);
        Const("SPINE_TREE_DEPTH", TreeDepth);
        Const("SPINE_TREE_TOO_DEEP", TreeTooDeep);
        Const("SPINE_META_HEADER_WORDS", MetaHeaderWords);
        foreach ((string name, long offset) in Regions())
            Linked64($"SPINE_AT_{name}", offset);
        Const("SPINE_DEAD_DELETED", DeadDeleted);
        Const("SPINE_DEAD_STEP_SHIFT", DeadStepShift);
        foreach (SpineWorldCap cap in Enum.GetValues<SpineWorldCap>())
            Const($"SPINE_ERR_{cap.ToString().ToUpperInvariant()}", (int)cap);
        return sb.ToString();
    }

    private IEnumerable<(string, long)> Regions() =>
    [
        ("NODES", Nodes), ("FREE_IDS", FreeIds), ("CHANGE_OF", ChangeOf), ("ARCHS", Archs), ("ARCH_HASH", ArchHash),
        ("FOLD", Fold), ("CHANGES", ChangeRecords), ("MISSES", Misses), ("HOLES", Holes),
        ("TOUCHED_TARGETS", TouchedTargets), ("TOUCHED_SOURCES", TouchedSources), ("TREE_ROWS", TreeRows),
        ("TREE_ENTRIES", TreeEntryList), ("TREE_REWRITES", TreeRewrites), ("TREE_DELETES", TreeDeletes), ("TREE_META", TreeMeta),
        ("FREE_BLOCKS", FreeBlocks),
        ("QUERIES", QueryState), ("VALUES", Values), ("POOL", Pool),
    ];
}
