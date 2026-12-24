using System.Collections.Generic;
using System.Linq;
using System.Text;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Spawns written one after another, each with what is added to it and the parent it goes under, as one loop over a table
/// (<see cref="SpinePartCases"/>): a scene, or the parts a panel makes a row of. Each entity is one command, as
/// <see cref="SpineWholeSpawn"/> makes it, in the order written.
/// </summary>
internal static class SpineSpawnRun
{
    /// <summary>Fewer than this many are as short by themselves.</summary>
    private const int Least = 2;

    private readonly record struct Part(string Name, string? Arguments, int Line);

    /// <param name="Parent">Its parent as written, or null.</param>
    /// <param name="Seen">Whether what follows can name it: it isn't in braces of its own.</param>
    /// <param name="End">Its last token.</param>
    private sealed record Made(string Name, string? Parent, List<Part> Parts, bool Seen, int End);

    /// <param name="k">The first's <c>{</c> or <c>Entity</c>.</param>
    /// <param name="lowered">What stands in place of them, on as many lines.</param>
    /// <param name="end">The last one's last token.</param>
    public static bool TryLower(List<XsToken> tokens, int k, string body, HashSet<string> components, HashSet<string> tags, IReadOnlySet<string> words,
        out string lowered, out int end)
    {
        (lowered, end) = ("", k);
        // The first under an unbraced if stands apart from the rest.
        if (!(tokens[k].Is("{") || tokens[k].Is("Entity")) || k > 0 && tokens[k - 1].Text is not (";" or "{" or "}"))
            return false;
        List<Made> made = [];
        HashSet<string> names = [];
        for (int at = k; Read(tokens, at, body, components, tags, names) is { } one; at = one.End + 1)
        {
            made.Add(one);
            names.Add(one.Name);
        }

        if (made.Count < Least)
            return false;
        end = made[^1].End;
        int last = end;
        HashSet<string> later = [.. tokens.Skip(last + 1).Where(t => t.IsWord && names.Contains(t.Text)).Select(t => t.Text)];
        lowered = Text(made, later, tags, new SpinePartCases(words), tokens[k].Line, tokens[last].Line);
        return true;
    }

    /// <summary>The spawn at <paramref name="at"/>, or null when there is none or it says more than what it is made of.</summary>
    /// <param name="names">Those before it: only its parent may be one of them.</param>
    private static Made? Read(List<XsToken> tokens, int at, string body, HashSet<string> components, HashSet<string> tags, HashSet<string> names)
    {
        bool braced = at < tokens.Count && tokens[at].Is("{");
        at += braced ? 1 : 0;
        // In braces, its parent may be named first: { Entity p = …; Entity e = spawn; …; add child e to p; }
        (string? alias, string aliased) = (null, "");
        if (braced && at + 3 < tokens.Count && tokens[at].Is("Entity") && tokens[at + 2].Is("=") && !tokens[at + 3].Is("spawn"))
        {
            int stop = SpineBodyLowerer.FindStop(tokens, at + 3, ";");
            if (stop >= tokens.Count)
                return null;
            (alias, aliased) = (tokens[at + 1].Text, Written(tokens, at + 3, stop, body));
            at = stop + 1;
        }

        if (at + 4 >= tokens.Count || !tokens[at].Is("Entity") || !tokens[at + 2].Is("=") || !tokens[at + 3].Is("spawn") || !tokens[at + 4].Is(";"))
            return null;
        string name = tokens[at + 1].Text;
        if (names.Contains(name) && !braced)
            return null;
        at += 4;
        List<Part> parts = [];
        while (SpineWholeSpawn.Next(tokens, at, body, name, components, tags, out int stop) is { } part)
        {
            bool repeats = parts.Any(p => p.Name == part.Name);
            if (repeats || Enumerable.Range(at + 2, stop - at - 4).Any(i => tokens[i].Is(name) || tokens[i].Is(alias ?? name) || names.Contains(tokens[i].Text)))
                return null;
            parts.Add(new Part(part.Name, part.Arguments, tokens[at + 2].Line));
            at = stop;
        }

        string? parent = null;
        if (at + 3 < tokens.Count && tokens[at + 1].Is("add") && tokens[at + 2].Is("child") && tokens[at + 3].Is(name))
        {
            int stop = SpineBodyLowerer.FindStop(tokens, at + 4, ";");
            if (!tokens[at + 4].Is("to") || stop >= tokens.Count || Enumerable.Range(at + 5, stop - at - 5).Any(i => tokens[i].Is("at") || tokens[i].Is(name)))
                return null;
            parent = Written(tokens, at + 5, stop, body);
            parent = parent == alias ? aliased : parent;
            at = stop;
        }

        if (braced && !tokens[++at].Is("}") || parts.Count == 0)
            return null;
        // A parent worked out from one before it isn't known until that one is made.
        if (parent is not null && !names.Contains(parent) && XSlang.Lexer.Read(parent, "<spine-parent>").Any(t => names.Contains(t.Text)))
            return null;
        return new Made(name, parent, parts, !braced, at);
    }

    private static string Written(List<XsToken> tokens, int from, int to, string body) => body[tokens[from].Start..tokens[to].Start].Trim().ReplaceLineEndings(" ");

    private static string Text(List<Made> made, HashSet<string> later, HashSet<string> tags, SpinePartCases cases, int line, int lastLine)
    {
        // Every value first: a hole all of a kind's values have the same number in isn't an argument.
        List<List<SpinePartCases.Value?>> values = [.. made.Select(m => m.Parts.Select(p =>
            tags.Contains(p.Name) ? (SpinePartCases.Value?)null : cases.Add(p.Name, p.Arguments ?? "", p.Line)).ToList())];

        // Entities made of the same kinds of value in the same order are one shape.
        List<string> shapes = [], parts = [], rows = [], outside = [];
        Dictionary<string, int> shapeOf = [];
        Dictionary<string, int> placeOf = [];
        int partCount = 0;
        for (int i = 0; i < made.Count; i++)
        {
            Made one = made[i];
            string key = string.Join(' ', one.Parts.Select((p, j) => values[i][j] is { } v ? $"{v.Case}" : p.Name));
            if (!shapeOf.TryGetValue(key, out int shape))
            {
                shapeOf[key] = shape = shapes.Count;
                string[] kinds = [.. one.Parts.Where(p => !tags.Contains(p.Name)).Select(p => p.Name)];
                shapes.Add($"uint4({partCount}u, {one.Parts.Count}u, {(kinds.Length == 0 ? "0u" : string.Join(" + ", kinds.Select(n => $"_spineStride_{n}")))}, 0u)");
                int argument = 0;
                for (int j = 0; j < one.Parts.Count; j++, partCount++)
                {
                    string name = one.Parts[j].Name;
                    if (values[i][j] is not { } value)
                    {
                        parts.Add($"uint4(_spineTagBit_{name}, 0u, SPINE_NONE, 0u)");
                        continue;
                    }

                    // Its place among the entity's components, by kinds only the linked plan knows.
                    string before = string.Concat(kinds.Where(n => n != name).Select(n => $" + (_spineCompBit_{n} < _spineCompBit_{name} ? _spineStride_{n} : 0u)"));
                    parts.Add($"uint4(_spineCompBit_{name}, SPINE_WHOLE_KEY{before}, {value.Case}u, {argument}u)");
                    argument += cases.Width(value.Case);
                }
            }

            int parent = 0;
            if (one.Parent is { } written && !placeOf.TryGetValue(written, out parent))
            {
                outside.Add(written);
                placeOf[written] = parent = made.Count + outside.Count;
            }

            rows.Add($"uint3({shape}u, {parent}u, {cases.ArgumentsAt}u)");
            foreach (SpinePartCases.Value? value in values[i])
                if (value is { } v)
                    cases.Write(v);
            if (one.Seen)
                placeOf[one.Name] = i + 1;
        }

        var sb = new StringBuilder();
        List<(string Name, int At)> kept = [.. made.Select((m, i) => (m.Name, m.Seen && later.Contains(m.Name) ? i : -1)).Where(m => m.Item2 >= 0)];
        foreach ((string name, _) in kept)
            sb.Append($"Entity {name}; ");
        sb.Append($"{{ static const uint3 _spawns[{rows.Count}] = {{ {string.Join(", ", rows)} }}; ");
        sb.Append($"static const uint4 _shapes[{shapes.Count}] = {{ {string.Join(", ", shapes)} }}; ");
        sb.Append($"static const uint4 _parts[{parts.Count}] = {{ {string.Join(", ", parts)} }}; ").Append(cases.Tables);
        sb.Append($"Entity _made[{made.Count}]; uint _ids[{1 + made.Count + outside.Count}]; ");
        for (int i = 0; i < outside.Count; i++)
            sb.Append($"_ids[{1 + made.Count + i}] = _spineIdOf({outside[i]}); ");
        sb.Append($"[loop] for (uint _r = 0u; _r < {made.Count}u; _r++) {{ uint3 _spawn = _spawns[_r]; uint4 _shape = _shapes[_spawn.x]; ");
        sb.Append("Entity _e = _spineSpawnId(); _made[_r] = _e; _ids[_r + 1u] = _e.id; uint64_t _whole = _spineSpawnWhole(_e, _shape.z); if (_whole != 0ull) { ");
        sb.Append("for (uint _w = 0u; _w < SPINE_KEY_WORDS; _w++) ((uint*)_whole)[_w] = 0u; ");
        sb.Append("[loop] for (uint _p = 0u; _p < _shape.y; _p++) { uint4 _part = _parts[_shape.x + _p]; uint _a = _spawn.z + _part.w; ");
        sb.Append("for (uint _w = 0u; _w < SPINE_KEY_WORDS; _w++) ((uint*)_whole)[_w] |= _spineKeyWord(_part.x, _w); uint64_t _to = _whole + uint64_t(_part.y); ");
        sb.Append(cases.Switch("_part.z", ref line));
        sb.Append("} } if (_spawn.y != 0u) _spineTreeAdopt(_e.id, _ids[_spawn.y]); } ");
        foreach ((string name, int at) in kept)
            sb.Append($"{name} = _made[{at}]; ");
        return sb.Append('}').Append('\n', System.Math.Max(0, lastLine - line)).ToString();
    }
}
