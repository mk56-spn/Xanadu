using System;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The entities that have a component or a tag, as rows for the IDE's DATA table (Docs/engine.md §4), in the IDE's builds
/// only, as <see cref="SpineWorldList"/> is. While the host sets <see cref="Ask"/> to a number (not 0), a frame's last step
/// writes a window of kind <see cref="Kind"/>'s rows, from row <see cref="First"/>, into its own list
/// (<see cref="List"/>), which the host asks back like any other (<c>IGpuBridge.AskBuffer</c>): a row an entity, its id then
/// the component's words, in the world's own order (archetype by archetype, as a query goes over them). Each thread finds
/// its row by walking the archetypes' counts; thread 0 stamps the head with the ask's number and the rows in all.
/// </summary>
public static class SpineKindRows
{
    public const string Ask = "spineRowsAsk", Kind = "spineRowsKind", First = "spineRowsFirst";

    internal const string Step = "spine_kind_rows";
    private const string Local = "rows";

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
        Uniforms = [.. ir.Uniforms, new SpineUniform(Ask, "uint", ""), new SpineUniform(Kind, "uint", ""), new SpineUniform(First, "uint", "")],
        Doll1Systems =
        [
            .. ir.Doll1Systems,
            new SpineDoll1System(Step, IsPublic: false, new GroupsDomain((MostRows / 256).ToString(), "256"), [], [], [], null, $"{Ask} != 0u", null,
                $"_spineKindRow(_tid.x, {Local});", [], [new SpineLocalList(Step, Local, "uint", Words.ToString())], 0, "spine-kind-rows"),
        ],
    };

    /// <summary>Whether <paramref name="name"/> is one of the rows' scalars or their list (as the plan names or shows it), not the author's.</summary>
    public static bool Owns(string name) => name is Ask or Kind or First or List || name == $"{Step}.{Local}";

    /// <summary>Whether <paramref name="plan"/> reads its kinds out (the IDE's builds).</summary>
    public static bool In(SpinePlan plan) => plan.Lists.Any(l => l.Name == List);

    /// <summary>The step's body, in the plan module (it reads every kind); empty in a plan without it.</summary>
    internal static string Header(SpineSlots slots) => !slots.Lists.Any(l => l.Name == List) ? "" : $$"""
        void _spineKindRow(uint thread, uint* o)
        {
            uint kind = {{Kind}}, stride = kind < _spineComponentKinds ? _spineStrides[kind] : 0u;
            uint words = min(1u + stride / 4u, {{MostRowWords}}u), want = {{First}} + thread;
            uint total = 0u, arch = SPINE_NONE, at = 0u;
            uint archs = min(_spineWorld()->archCount, SPINE_ARCHS);
            for (uint a = 0u; a < archs; a++)
            {
                if (!_spineArchHas(a, kind)) continue;
                uint count = _spineArch(a)[SPINE_A_COUNT];
                if (want >= total && want - total < count) { arch = a; at = want - total; }
                total += count;
            }
            if (thread == 0u) { o[0] = {{Ask}}; o[1] = total; o[2] = {{First}}; o[3] = kind; }
            if (arch == SPINE_NONE || (thread + 1u) * words > {{Words - Head}}u) return;
            uint* row = o + {{RowsAt}}u + thread * words;
            row[0] = _spineIds(arch)[at] & ~SPINE_LEAVING;
            if (words == 1u) return;
            uint* from = (uint*)(_spineColumn(arch, kind) + uint64_t(at) * uint64_t(stride));
            for (uint w = 1u; w < words; w++) row[w] = from[w - 1u];
        }

        """;

    /// <summary>
    /// The window in <paramref name="bytes"/> when it answers ask <paramref name="ask"/> for a kind
    /// <paramref name="stride"/> bytes big (0 for a tag): the first row it holds, the rows there are in all and its whole
    /// rows; null when the bytes answer another ask.
    /// </summary>
    public static (long First, long Total, byte[] Rows)? Read(ReadOnlySpan<byte> bytes, uint ask, int stride)
    {
        if (bytes.Length < Words * 4 || BitConverter.ToUInt32(bytes) != ask)
            return null;
        long total = BitConverter.ToUInt32(bytes[4..]), first = BitConverter.ToUInt32(bytes[8..]);
        int rows = (int)Math.Clamp(total - first, 0, WindowRows(stride));
        return (first, total, bytes.Slice(RowsAt * 4, rows * RowBytes(stride)).ToArray());
    }
}
