using System.Collections.Generic;
using System.Linq;
using System.Text;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A spawn and the components and tags added to it right after, recorded as one command: <c>Entity e = spawn; add A(…) to e;
/// add Tag to e;</c>. What the entity is made of is known as it is compiled, so its key and its values go into one block of
/// the value arena (<c>_spineSpawnWhole</c>) and playback puts it straight into its archetype, with nothing to fold. An add
/// under a condition, a relation or a kind added again is a command of its own, played after.
/// </summary>
internal static class SpineWholeSpawn
{
    /// <param name="Lines">How many lines it is after the one before it.</param>
    internal readonly record struct Part(string Name, string? Arguments, int Lines);

    /// <param name="k">The token <c>spawn</c>.</param>
    /// <param name="lowered">What stands in place of it and its adds.</param>
    /// <param name="end">The last add's <c>;</c>.</param>
    public static bool TryLower(List<XsToken> tokens, int k, string body, HashSet<string> components, HashSet<string> tags, out string lowered, out int end)
    {
        (lowered, end) = ("", k + 1);
        // Its own statement: under an unbraced if, the adds after it aren't.
        int first = k - 2;
        if (first < 0 || k + 1 >= tokens.Count || !tokens[k - 1].Is("=") || !tokens[first].IsWord || !tokens[k + 1].Is(";"))
            return false;
        if (first > 0 && tokens[first - 1].Is("Entity"))
            first--;
        if (first > 0 && tokens[first - 1].Text is not (";" or "{" or "}"))
            return false;

        string entity = tokens[k - 2].Text;
        List<Part> parts = [];
        while (Next(tokens, end, body, entity, components, tags, out int stop) is { } part && parts.All(p => p.Name != part.Name))
        {
            parts.Add(part);
            end = stop;
        }

        if (parts.Count == 0)
            return false;
        lowered = Text(entity, parts, tags);
        return true;
    }

    /// <summary>The add to <paramref name="entity"/> after the <c>;</c> at <paramref name="at"/>, when it is one of a component or a tag.</summary>
    internal static Part? Next(List<XsToken> tokens, int at, string body, string entity, HashSet<string> components, HashSet<string> tags, out int stop)
    {
        stop = at;
        if (at + 2 >= tokens.Count || !tokens[at + 1].Is("add") || !SpineBodyLowerer.TryFindTopLevel(tokens, at + 2, "to", ";", out int to, out int semi)
            || semi != to + 2 || !tokens[to + 1].Is(entity))
            return null;
        XsToken name = tokens[at + 2];
        bool bare = to == at + 3;
        if (tags.Contains(name.Text) ? !bare : !components.Contains(name.Text) || !bare && !(tokens[at + 3].Is("(") && tokens[to - 1].Is(")")))
            return null;
        stop = semi;
        return new Part(name.Text, bare ? null : body[tokens[at + 3].End..tokens[to - 1].Start].Trim(), tokens[semi].Line - tokens[at].Line);
    }

    private static string Text(string entity, List<Part> parts, HashSet<string> tags)
    {
        List<string> made = [.. parts.Select(p => p.Name).Where(n => !tags.Contains(n))];
        IEnumerable<string> bits = parts.Select(p => tags.Contains(p.Name) ? $"_spineTagBit_{p.Name}" : $"_spineCompBit_{p.Name}");
        string bytes = made.Count == 0 ? "0u" : string.Join(" + ", made.Select(n => $"_spineStride_{n}"));
        var sb = new StringBuilder($"_spineSpawnId(); {{ uint64_t _whole = _spineSpawnWhole({entity}, {bytes}); ");
        sb.Append("if (_whole != 0ull) for (uint _w = 0u; _w < SPINE_KEY_WORDS; _w++) ((uint*)_whole)[_w] = ");
        sb.AppendJoin(" | ", bits.Select(b => $"(({b} >> 5u) == _w ? 1u << ({b} & 31u) : 0u)")).Append(';');
        foreach (Part part in parts)
        {
            sb.Append('\n', part.Lines);
            if (tags.Contains(part.Name))
                continue;
            // Its place among the entity's components, by kinds only the linked plan knows.
            string kind = $"_spineCompBit_{part.Name}";
            string before = string.Concat(made.Where(n => n != part.Name).Select(n => $" + (_spineCompBit_{n} < {kind} ? _spineStride_{n} : 0u)"));
            sb.Append($" {{ {SpineStructInit.Lower(part.Name, part.Arguments ?? "")} if (_whole != 0ull) *({part.Name}*)(_whole + uint64_t(SPINE_WHOLE_KEY{before})) = _av; }}");
        }

        return sb.Append(" }").ToString();
    }
}
