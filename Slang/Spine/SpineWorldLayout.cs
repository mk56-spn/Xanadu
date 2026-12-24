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
    Values,
    QueryArchetypes,
    DeadTarget,
    Threads,
    FreeBlocks,
    Statements,
    Fold,
    Changes,
    Events,
    Relations,
    Index,
    Tree,
    Buffers,
}

/// <summary>
/// How a Spine world's archetype storage is laid out, mirroring Friflo's model. What grows with the world has a buffer
/// of its own, sized by one number the shaders read from the frame's uniform: the entity tables (<see cref="EntityBytes"/>
/// an id), the archetype records (<see cref="ArchWords"/>), the command stream and its values, and what a playback works
/// in (<see cref="FoldBytes"/> a command, <see cref="ChangeBytes"/> a changed entity). The rest is one buffer of fixed
/// regions with the heap pool every archetype's columns live in last, so it grows in place. What a new world has room
/// for comes from the plan, an archetype record's size from its kind count: a prefab is no kind, only a number in the key. Offsets are bytes, 16-aligned.
/// </summary>
public sealed record SpineWorldLayout
{
    /// <summary>Words at the start of the world meta that count and report (<see cref="SpineWorldCap"/> errors first).</summary>
    public const int ErrorWords = 20;

    /// <summary>Counter words after the error words (SpineAbi's SpineWorldMeta; SpineWorldGauges and SpineInspector read them).</summary>
    public const int CounterWords = 16;

    /// <summary>The stage a held playback goes on from (SpinePlaybackCodegen), 0 while there is none.</summary>
    public const int PlaybackPendingWord = ErrorWords + CounterWords;

    /// <summary>The step that recorded the held playback: it goes on, and its events run, under that step.</summary>
    public const int PlaybackStepWord = PlaybackPendingWord + 1;

    /// <summary>The held playback's round.</summary>
    public const int PlaybackRoundWord = PlaybackPendingWord + 2;

    /// <summary>
    /// Not 0 while the world stands still (<c>_spineHold</c>): a playback found no room for what it is to do, before it
    /// did any of it. No step runs until the host has made the room and cleared this.
    /// </summary>
    public const int HeldWord = PlaybackPendingWord + 3;

    /// <summary>The most draws one stream of a target took, past the cap too (the draw sort keeps it).</summary>
    public const int DrawPeakWord = PlaybackPendingWord + 4;

    /// <summary>The most meshlets one look drew over one meshlet system, past the cap too (the draw sort keeps it).</summary>
    public const int MeshletPeakWord = PlaybackPendingWord + 5;

    /// <summary>Header words of the world meta: errors, counters, the held playback's state and the draw peaks.</summary>
    public const int MetaHeaderWords = PlaybackPendingWord + 20;

    /// <summary>What <see cref="PlaybackPendingWord"/> says of a step that found no room before it did anything (<c>_spineSpawnStart</c>): it runs again, whole.</summary>
    public const int AgainStage = 5;

    /// <summary>The <c>_spineFrame.phase</c> a held playback was recorded in: which of a frame's steps (<see cref="SpineStepCode"/>).</summary>
    public const int PlaybackPhaseWord = PlaybackPendingWord + 6;

    /// <summary>Where the game's clock stood when a frame's steps were over, in ticks, and the speed (a float) it runs at, 0 while it is paused.</summary>
    public const int StepAtWord = PlaybackPendingWord + 8, StepSpeedWord = PlaybackPendingWord + 9;

    /// <summary>The number of the frame the world is held in (<c>_spineFrame.frame</c>).</summary>
    public const int HeldFrameWord = StepSpeedWord + 5;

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

    /// <summary>The most ids a world grows to: a pass over them is one row of dispatched groups.</summary>
    public const int MostIds = 65535 * 64;

    /// <summary>The most archetypes a world grows to: their hash has this many places twice over from the start.</summary>
    public const int MostArchetypes = 1 << 16;

    /// <summary>The most commands a step records, and the most value bytes its adds carry.</summary>
    public const int MostCommands = 1 << 24, MostValueBytes = 1 << 30;

    /// <summary>Bytes an id takes in the entity tables: its node, its place in the tree, a free-stack entry and its change.</summary>
    public const int EntityBytes = NodeBytes + TreeRowBytes + 8;

    public const int NodeBytes = 12, TreeRowBytes = 16;

    /// <summary>Bytes a command takes in the fold: two hash slots, and two entries and two rewrites of the entity tree's.</summary>
    public const int FoldBytes = 96;

    /// <summary>The step an init runs as when it only makes what the world's tables grew by.</summary>
    public const uint TablesGrew = 0xFFFFFFFEu;

    /// <summary>Threads an init takes to cover the tables of a world with room for these: one an id, one a slot of the fold.</summary>
    public static long TableThreads(int ids, int fold) => Math.Max(ids, 2L * fold);

    public SpineWorldLayout(int ids, int cpuIds, int components, int tags, int queries, int archetypes = 4096,
        int commands = 1 << 19, int valueBytes = 16 << 20, long poolBytes = 32L << 20, SpineRowNotes? notes = null)
    {
        Notes = notes ?? SpineRowNotes.None;
        // Whole fours, so every region of the entity tables starts 16-aligned.
        Ids = (ids + 3) & ~3;
        CpuIds = cpuIds;
        Components = components;
        Kinds = components + tags;
        if (Kinds > SpineKinds.Most)
            throw new System.InvalidOperationException($"a Spine world holds {SpineKinds.Most} component and tag kinds; this plan has {Kinds} (a command keeps its kind in 8 bits)");
        KindWords = Math.Max(1, (Kinds + 31) / 32);
        if (ids > MostIds)
            throw new System.InvalidOperationException($"a Spine world holds {MostIds} entity ids; this plan asks {ids}");
        if (archetypes > MostArchetypes)
            throw new System.InvalidOperationException($"a Spine world holds {MostArchetypes} archetypes; this plan asks {archetypes}");
        Queries = Math.Max(1, queries);
        Archetypes = archetypes;
        Commands = commands;
        ValueBytes = valueBytes;
        PoolBytes = poolBytes;

        long at = 0;
        long Region(long bytes)
        {
            long start = at;
            at += (bytes + 15) & ~15L;
            return start;
        }

        ArchHash = Region(4L * 2 * MostArchetypes);
        TouchedTargets = Region(4L * MostArchetypes);
        TreeMeta = Region(4L * TreeMetaWords);
        FreeBlocks = Region(4L * BlockClasses * (FreePerClass + 1));
        QueryState = Region(4L * QueryWords * Queries);
        Pool = Region(poolBytes);
        Bytes = at;
    }

    /// <summary>The words a row has beside its components.</summary>
    public SpineRowNotes Notes { get; }

    public int Ids { get; }
    public int CpuIds { get; }
    public int Components { get; }
    public int Kinds { get; }

    /// <summary>The key's words of a bit a kind.</summary>
    public int KindWords { get; }

    /// <summary>An archetype's key: its kinds, then the number of the prefab its entities were made from (0: none).</summary>
    public int KeyWords => KindWords + 1;

    public int Queries { get; }
    public int Archetypes { get; }
    public int Commands { get; }
    public int ValueBytes { get; }
    public long PoolBytes { get; }

    /// <summary>
    /// Commands a new world's playback has room to fold, a power of two for its hash: fewer than a step may record, since
    /// a playback of more is held until there is room for it.
    /// </summary>
    public int Fold => (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(Commands, 16, 1 << 17));

    /// <summary>The entity tree's counters: tree commands claimed, entries, deleted members, rewrites, changes so far, sort size.</summary>
    public const int TreeMetaWords = 8;

    /// <summary>
    /// An archetype's words: count, capacity, block, row bytes, then playback's scratch (incoming, leaving, hole base,
    /// holes claimed, tail filled, old block, old capacity, flags), its key, and each component's byte offset per row of
    /// capacity inside the block (all ones when it lacks that component), then each note's (<see cref="SpineRowNotes"/>). The offsets have a word for every kind the
    /// key can hold, so a component more doesn't move the regions after the archetypes (every entry reads them:
    /// Docs/xslang/spine.md §9.6).
    /// </summary>
    public int ArchWords => 12 + KeyWords + 32 * KindWords + Notes.Count;

    /// <summary>A change record's words: entity, old archetype, flags, target, slot, source row, then its new key.</summary>
    public int ChangeWords => 6 + KeyWords;

    /// <summary>Bytes a changed entity takes in a playback: its record, a word each in the lists of misses and tree deletes, and a place in the two that order what arrives and what leaves.</summary>
    public int ChangeBytes => 4 * (ChangeWords + 6);

    /// <summary>What a new world's tables take beside its buffer.</summary>
    public long TableBytes => (long)Ids * EntityBytes + 4L * ArchWords * Archetypes + 16L * Commands + ValueBytes + (long)Fold * (FoldBytes + ChangeBytes);

    /// <summary>A query's words: archetypes seen, matched, rows, then the matched archetypes and their row prefix.</summary>
    public int QueryWords => 4 + QueryArchetypes + QueryArchetypes + 1;

    public long ArchHash { get; }
    public long TouchedTargets { get; }
    public long TreeMeta { get; }
    public long FreeBlocks { get; }
    public long QueryState { get; }
    public long Pool { get; }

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
        void Live(string name, string value) => sb.AppendLine($"property uint {name} {{ get {{ return {value}; }} }}");
        Live("SPINE_ENTITIES", "_spineFrame.ids");
        Linked("SPINE_CPU_ENTITIES", CpuIds);
        Linked("SPINE_KINDS", Kinds, SpineLink.Plan);
        Linked("SPINE_COMPONENTS", Components, SpineLink.Plan);
        Linked("SPINE_KEY_WORDS", KeyWords);
        Linked("SPINE_NOTES", Notes.Count);
        Linked("SPINE_NOTES_WRITTEN", Notes.FirstWritten);
        Live("SPINE_ARCHS", "_spineFrame.archs");
        Linked("SPINE_ARCH_WORDS", ArchWords);
        Const("SPINE_HASH", 2L * MostArchetypes);
        Live("SPINE_CMDS", "_spineFrame.commands");
        Live("SPINE_FOLD", "2u * _spineFrame.fold");
        Live("SPINE_CHANGES", "_spineFrame.changes");
        Linked("SPINE_CHANGE_WORDS", ChangeWords);
        Live("SPINE_VALUE_BYTES", "_spineFrame.valueBytes");
        Live("SPINE_TREE_ENTRIES", "2u * _spineFrame.fold");
        Const("SPINE_QUERY_WORDS", QueryWords);
        Linked("SPINE_QUERIES", Queries, SpineLink.Plan);
        Const("SPINE_QUERY_ARCHS", QueryArchetypes);
        Const("SPINE_FREE_PER_CLASS", FreePerClass);
        Const("SPINE_MIN_CAPACITY", MinCapacity);
        Const("SPINE_VOID_BYTES", VoidBytes);
        Const("SPINE_MOST_IDS", MostIds);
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
        ("ARCH_HASH", ArchHash), ("TOUCHED_TARGETS", TouchedTargets), ("TREE_META", TreeMeta), ("FREE_BLOCKS", FreeBlocks),
        ("QUERIES", QueryState), ("POOL", Pool),
    ];
}
