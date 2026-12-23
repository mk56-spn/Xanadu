using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Frames;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A module's singletons and what each is made of (<see cref="FrameCompiler.FirstParts"/>), as a table and one loop over it.
/// Writing the values is all that is spelled out: they go straight into the value arena, one after another, and the loop
/// spawns, tags and records by the table's kinds. Every add spelled out on its own is some 8 KB of SPIR-V, and the driver
/// takes a second for a panel's worth where the loop takes it 30 ms.
/// </summary>
internal static class SpineFirstParts
{
    /// <summary>In a row's kind: the row starts a singleton, whose parts follow.</summary>
    private const string Single = "0x80000000u";

    /// <param name="k">The token <see cref="FrameCompiler.FirstParts"/>: <c>(made) { spawn row; add X(…) to it; add Tag to it; … }</c>.</param>
    public static bool TryLower(List<XsToken> tokens, int k, string body, HashSet<string> tags, IReadOnlySet<string> words, IReadOnlyList<SpineIndexSlot>? indexes,
        out string lowered, out int end)
    {
        (lowered, end) = ("", k);
        if (tokens[k].Text != FrameCompiler.FirstParts)
            return false;
        string made = tokens[k + 2].Text;
        List<string> singles = [], marks = [];
        List<(string Kind, string Bytes, SpinePartCases.Value? Value)> parts = [];
        var cases = new SpinePartCases(words);
        int at = k + 5;
        while (!tokens[at].Is("}"))
        {
            bool single = tokens[at].Is("spawn");
            XsToken head = tokens[at + 1];
            int semi = SpineBodyLowerer.FindStop(tokens, at + 1, ";");
            string text = body[head.Start..tokens[single ? semi : semi - 2].Start].Trim();
            at = semi + 1;
            if (single)
            {
                parts.Add((Single, "0u", null));
                singles.Add(text);
            }
            else if (tags.Contains(head.Text))
                parts.Add(($"_spineTagBit_{head.Text}", "0u", null));
            else
            {
                string arguments = text.EndsWith(')') ? text[(text.IndexOf('(') + 1)..^1].Trim() : "";
                parts.Add(($"_spineCompBit_{head.Text}", $"_spineStride_{head.Text}", cases.Add(head.Text, arguments, head.Line)));
                if (indexes?.FirstOrDefault(i => i.ComponentKind >= 0 && i.Name == head.Text) is { } indexed)
                    marks.Add($"_spineIndexMark_{indexed.Name}();");
            }
        }

        end = at;
        List<string> rows = [];
        foreach ((string kind, string bytes, SpinePartCases.Value? value) in parts)
        {
            rows.Add($"uint4({kind}, {bytes}, {(value is { } of ? $"{of.Case}u" : "SPINE_NONE")}, {cases.ArgumentsAt}u)");
            if (value is { } v)
                cases.Write(v);
        }

        int line = tokens[k].Line;
        var sb = new StringBuilder("{ ");
        sb.Append($"static const uint4 _rows[{rows.Count}] = {{ {string.Join(", ", rows)} }}; ").Append(cases.Tables);
        sb.Append($"uint _bytes = 0u; for (uint _r = 0u; _r < {rows.Count}u; _r++) _bytes += _rows[_r].y; ");
        sb.Append("uint _at = _spineValueAlloc(_bytes); ");
        sb.Append($"Entity _ones[{singles.Count}]; ");
        for (int i = 0; i < singles.Count; i++)
            sb.Append($"_ones[{i}] = {singles[i]}; ");
        sb.AppendJoin(' ', marks.Distinct());
        sb.Append($$"""
             uint* _made = (uint*){{made}}; uint _one = 0u; Entity _e = ENTITY_NONE;
            if (_at != SPINE_NONE) [loop] for (uint _r = 0u; _r < {{rows.Count}}u; _r++)
            {
                uint4 _row = _rows[_r];
                bool _new = _made[_r] == 0u;
                _made[_r] = 1u;
                if (_row.x == {{Single}}) { if (_new) _ones[_one] = _spineSpawn(); _e = _ones[_one++]; continue; }
                uint _value = _at;
                _at += _row.y;
                if (!(_new && _spineSame(_e))) continue;
                uint _a = _row.w;
                uint64_t _to = _spineValuesAt() + uint64_t(_value);
                {{cases.Switch("_row.z", ref line)}}
                _spineAddRow(_e.id, _row.x, _row.y, _value);
            }

            """);
        for (int i = 0; i < singles.Count; i++)
            sb.Append($"{singles[i]} = _ones[{i}]; ");
        lowered = sb.Append('}').ToString();
        return true;
    }
}
