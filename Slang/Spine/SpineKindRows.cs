using System;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The entities that have a component or a tag, as rows for the IDE's DATA table (Docs/engine.md §4), in the IDE's builds
/// only, as <see cref="SpineWorldList"/> is. While the host sets <see cref="Request"/> to a number (not 0), a frame's last steps
/// write a window of kind <see cref="Kind"/>'s rows, from row <see cref="First"/>, into its own list
/// (<see cref="List"/>), which the host asks back like any other (<c>IGpuBridge.RequestBuffer</c>): a row an entity, its id then
/// the component's words, in the ids' order, so a row stays put while entities change archetype. The first step counts the
/// kind's entities in each block of ids; each thread of the second finds its row by walking those counts, then its
/// block, and thread 0 stamps the head with the ask's number and the rows in all.
/// </summary>
public static class SpineKindRows
{
    public const string Request = "spineRowsRequest", Kind = "spineRowsKind", First = "spineRowsFirst";

    public const string Step = "spine_kind_rows";
    private const string Local = "rows", CountStep = $"{Step}_count", Blocks = "blocks";

    /// <summary>The ids a count covers, and the threads of a counting group (a block each).</summary>
    private const int BlockIds = 256, CountThreads = 64;

    /// <summary>The list's name in the world, what the host asks back.</summary>
    public const string List = $"{Step}__{Local}";

    /// <summary>The most rows a window holds; a wide component's has fewer (<see cref="WindowRows"/>).</summary>
    public const int MostRows = 1024;

    private const int Head = 4, RowsAt = Head, Words = Head + (1 << 15);

    /// <summary>The most of a component one row shows, so a window always holds a screenful of rows.</summary>
    private const int MostRowWords = 256;

    /// <summary>The words of a row: the entity's id, then its component's row (none for a tag).</summary>
    private static int RowWords(int stride) => Math.Min(MostRowWords, 1 + ((stride + 15) & ~15) / 4);

    /// <summary>The bytes of a row for a component <paramref name="stride"/> bytes big; 0 for a tag.</summary>
    public static int RowBytes(int stride) => RowWords(stride) * 4;

    /// <summary>How many rows a window holds for a component <paramref name="stride"/> bytes big; 0 for a tag.</summary>
    public static int WindowRows(int stride) => Math.Min(MostRows, (Words - Head) / RowWords(stride));

    /// <summary><paramref name="ir"/> with the rows' scalars and step, last of the frame.</summary>
    internal static SpineIr Prepare(SpineIr ir) => ir.Doll1Systems.Any(s => s.Name == Step) ? ir : ir with
    {
        Uniforms = [.. ir.Uniforms, new SpineUniform(Request, "uint", ""), new SpineUniform(Kind, "uint", ""), new SpineUniform(First, "uint", "")],
        Doll1Systems =
        [
            .. ir.Doll1Systems,
            new SpineDoll1System(CountStep, IsPublic: false, new GroupsDomain($"(entityCount + {BlockIds * CountThreads - 1}u) / {BlockIds * CountThreads}u", CountThreads.ToString()),
                [], [], [], null, $"{Request} != 0u", null, $"_spineKindCount(_tid.x, {Blocks});", [],
                [new SpineLocalList(CountStep, Blocks, "uint", BlockCount(ir.WorldEntities).ToString())], 0, "spine-kind-rows"),
            new SpineDoll1System(Step, IsPublic: false, new GroupsDomain((MostRows / 256).ToString(), "256"), [CountStep], [], [], null, $"{Request} != 0u", null,
                $"_spineKindRow(_tid.x, {Local}, {CountStep}.{Blocks});", [], [new SpineLocalList(Step, Local, "uint", Words.ToString())], 0, "spine-kind-rows"),
        ],
    };

    /// <summary>The counts the world's ids take: whole counting groups, as the threads past the last id write theirs too.</summary>
    private static int BlockCount(int ids) => (ids + BlockIds * CountThreads - 1) / (BlockIds * CountThreads) * CountThreads;

    /// <summary>Whether <paramref name="step"/> is one of the rows' steps: the IDE's, not the program's.</summary>
    public static bool IsStep(string step) => step is Step or CountStep;

    /// <summary>Whether <paramref name="name"/> is one of the rows' scalars or their lists (as the plan names or shows it), not the author's.</summary>
    public static bool Owns(string name) => name is Request or Kind or First or List or $"{Step}.{Local}" or $"{CountStep}__{Blocks}" or $"{CountStep}.{Blocks}";

    /// <summary>Whether <paramref name="plan"/> reads its kinds out (the IDE's builds).</summary>
    public static bool In(SpinePlan plan) => plan.Lists.Any(l => l.Name == List);

    /// <summary>The steps' bodies, in the plan module (it reads every kind); empty in a plan without it.</summary>
    internal static string Header(SpineSlots slots) => !slots.Lists.Any(l => l.Name == List) ? "" : $$"""
        bool _spineKindHas(uint id, uint kind) { uint a = _spineNodes()[id].arch; return a != SPINE_NONE && _spineArchHas(a, kind); }
        void _spineKindCount(uint block, uint* blocks)
        {
            uint ids = min(_spineWorld()->sequenceId, SPINE_ENTITIES), count = 0u;
            for (uint id = block * {{BlockIds}}u; id < min((block + 1u) * {{BlockIds}}u, ids); id++)
                if (_spineKindHas(id, {{Kind}})) count++;
            blocks[block] = count;
        }
        void _spineKindRow(uint thread, uint* o, uint* blocks)
        {
            uint kind = {{Kind}}, stride = kind < _spineComponentKinds ? _spineStrides[kind] : 0u;
            uint words = min(1u + stride / 4u, {{MostRowWords}}u), want = {{First}} + thread;
            uint ids = min(_spineWorld()->sequenceId, SPINE_ENTITIES);
            uint total = 0u, block = SPINE_NONE, at = 0u;
            for (uint b = 0u; b * {{BlockIds}}u < ids; b++)
            {
                uint count = blocks[b];
                if (want >= total && want - total < count) { block = b; at = want - total; }
                total += count;
            }
            if (thread == 0u) { o[0] = {{Request}}; o[1] = total; o[2] = {{First}}; o[3] = kind; }
            if (block == SPINE_NONE || (thread + 1u) * words > {{Words - Head}}u) return;
            uint* row = o + {{RowsAt}}u + thread * words;
            uint id = block * {{BlockIds}}u;
            for (uint last = min(id + {{BlockIds}}u, ids) - 1u; id < last; id++)
                if (_spineKindHas(id, kind) && at-- == 0u) break;
            SpineNode n = _spineNodes()[id];
            row[0] = id;
            if (words == 1u) return;
            uint* from = (uint*)(_spineColumn(n.arch, kind) + uint64_t(n.row) * uint64_t(stride));
            for (uint w = 1u; w < words; w++) row[w] = from[w - 1u];
        }

        """;

    /// <summary>
    /// The window in <paramref name="bytes"/> when it answers ask <paramref name="request"/> for a kind
    /// <paramref name="stride"/> bytes big (0 for a tag): the first row it holds, the rows there are in all and its whole
    /// rows; null when the bytes answer another ask.
    /// </summary>
    public static (long First, long Total, byte[] Rows)? Read(ReadOnlySpan<byte> bytes, uint request, int stride)
    {
        if (bytes.Length < Words * 4 || BitConverter.ToUInt32(bytes) != request)
            return null;
        long total = BitConverter.ToUInt32(bytes[4..]), first = BitConverter.ToUInt32(bytes[8..]);
        int rows = (int)Math.Clamp(total - first, 0, WindowRows(stride));
        return (first, total, bytes.Slice(RowsAt * 4, rows * RowBytes(stride)).ToArray());
    }
}
