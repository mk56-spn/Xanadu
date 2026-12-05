using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Ranges the GPU keeps a frame at a time, for the IDE's pixel maps (<see cref="ValueMap"/>, <see cref="CostMap"/>):
/// code calls <c>xanaduRangeAdd(slot, v)</c> for every value it sees and <c>xanaduRange(slot)</c> for last frame's low
/// and high, so this frame paints against the whole of the last. The lowering adds them when called: a
/// <c>[Reported]</c> list (<see cref="List"/>, <see cref="Words"/> words a slot: this frame's low and high, then the
/// last's, each as an ordered key, <see cref="Key"/>) and a pass at the start of <c>graph()</c> that rolls it (a stack
/// without one gets one). Lines stay put.
/// </summary>
public static partial class FrameRanges
{
    /// <summary>The list the ranges are kept in, which the IDE reads back.</summary>
    public const string List = "xanaduRanges";

    /// <summary>How many ranges a stack can keep, and the words each takes.</summary>
    public const int Slots = 4, Words = 4;

    private const string RollPass = "xanaduRangesRoll";

    /// <summary><paramref name="source"/> with the ranges it calls for kept; unchanged when it calls none.</summary>
    public static string Lower(string source)
    {
        string code = BuildText.Blank(source);
        if (!Called().IsMatch(code))
            return source;
        Match entry = Entry().Match(code);
        int brace = entry.Success ? code.IndexOf('{', entry.Index + entry.Length) : -1;
        string graph = brace < 0 ? $"void graph() {{ {RollPass}(); }}\n" : "";
        // The roll goes in after graph()'s brace, on its line, so no line moves; without a graph, it gets one.
        string text = brace < 0 ? source : source[..(brace + 1)] + $" {RollPass}();" + source[(brace + 1)..];
        return text + $$"""

            #line 1 "ranges (generated)"
            [Reported] [Size({{Slots * Words}})] List<uint> {{List}};
            [Pass(1, over: 1)]
            void {{RollPass}}(uint i)
            {
                for (uint k = 0; k < {{Slots}}u; k++)
                {
                    uint at = k * {{Words}}u;
                    {{List}}[at + 2u] = {{List}}[at];
                    {{List}}[at + 3u] = {{List}}[at + 1u];
                    {{List}}[at] = 0xFFFFFFFFu;
                    {{List}}[at + 1u] = 0u;
                }
            }
            uint xanaduRangeKey(float v) { uint u = asuint(v); return (u & 0x80000000u) != 0u ? ~u : (u | 0x80000000u); }
            float xanaduRangeValue(uint k) { return asfloat((k & 0x80000000u) != 0u ? (k & 0x7FFFFFFFu) : ~k); }
            void xanaduRangeAdd(uint slot, float v)
            {
                if (isnan(v) || isinf(v))
                    return;
                uint xanaduBefore;
                InterlockedMin({{List}}[slot * {{Words}}u], xanaduRangeKey(v), xanaduBefore);
                InterlockedMax({{List}}[slot * {{Words}}u + 1u], xanaduRangeKey(v), xanaduBefore);
            }
            float2 xanaduRange(uint slot)
            {
                uint low = {{List}}[slot * {{Words}}u + 2u], high = {{List}}[slot * {{Words}}u + 3u];
                return high == 0u ? float2(0.0, 1.0) : float2(xanaduRangeValue(low), xanaduRangeValue(high));
            }

            """ + graph;
    }

    /// <summary>
    /// Last frame's range in <paramref name="slot"/>, from the list's reported bytes: null when nothing was added to it.
    /// </summary>
    public static (float Low, float High)? Read(ReadOnlySpan<byte> list, int slot)
    {
        ReadOnlySpan<uint> words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(list);
        int at = slot * Words;
        if (at + Words > words.Length || words[at + 3] == 0)
            return null;
        return (Value(words[at + 2]), Value(words[at + 3]));
    }

    /// <summary>The ordered key a float is kept as, so unsigned min and max order floats: negatives flipped, positives' sign set.</summary>
    public static uint Key(float value)
    {
        uint u = BitConverter.SingleToUInt32Bits(value);
        return (u & 0x80000000u) != 0 ? ~u : u | 0x80000000u;
    }

    private static float Value(uint key) => BitConverter.UInt32BitsToSingle((key & 0x80000000u) != 0 ? key & 0x7FFFFFFFu : ~key);

    [GeneratedRegex(@"\bxanaduRange(?:Add)?\s*\(")]
    private static partial Regex Called();

    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)")]
    private static partial Regex Entry();
}
