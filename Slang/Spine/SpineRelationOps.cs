using System.Collections.Generic;
using XSlang;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A relation in a body (Docs/xslang/spine.md §9.4f): <c>add R(…) to e;</c> (add, or replace the one under its key, at
/// playback), <c>remove R[key] from e;</c>, and the accessors <c>get/has/at/set&lt;R&gt;(e, …)</c>,
/// <c>count&lt;R&gt;(e)</c> and <c>relations&lt;R&gt;(e)</c>. The structural two only in a Doll 1 compute system.
/// </summary>
internal static class SpineRelationOps
{
    /// <summary>The accessor <c>word&lt;R&gt;(</c> calls, for a relation type <c>R</c>; null for anything else.</summary>
    public static string? Accessor(string word, string relation) => word switch
    {
        "get" => $"_spineGet_{relation}",
        "has" => $"_spineHas_{relation}",
        "at" => $"_spineAt_{relation}",
        "set" => $"_spineSet_{relation}",
        "count" => $"_spineRelCountOf_{relation}",
        "relations" => $"_spineRelations_{relation}",
        _ => null,
    };

    /// <summary><c>add R(…) to e;</c> or <c>remove R[key] from e;</c> at <paramref name="k"/>, for a relation type R.</summary>
    public static bool TryLower(IReadOnlyList<XsToken> tokens, int k, string body, IReadOnlySet<string> relations, bool doll1,
        out string lowered, out int end)
    {
        lowered = "";
        end = k;
        XsToken tok = tokens[k];
        if (tok.Text is not ("add" or "remove") || k + 1 >= tokens.Count || !tokens[k + 1].IsWord || !relations.Contains(tokens[k + 1].Text))
            return false;
        string name = tokens[k + 1].Text;
        string joint = tok.Text == "add" ? "to" : "from";
        int at = Find(tokens, k + 1, joint), semi = at < 0 ? -1 : Find(tokens, at + 1, ";");
        if (at < 0 || semi < 0)
            return false;
        if (!doll1)
            throw new XsError("<spine>", tok.Line, $"{tok.Text} {name}: adding and removing a relation is a structural change, which only a Doll 1 compute system records (not a fragment, geometry or corner system)");
        string entity = body[tokens[at + 1].Start..tokens[semi].Start].Trim();
        string between = body[tokens[k + 1].End..tokens[at].Start].Trim();
        if (tok.Text == "add")
        {
            string inner = between.StartsWith('(') && between.EndsWith(')') ? between[1..^1].Trim() : between;
            lowered = $"{{ {SpineBodyLowerer.LowerStructInit(name, inner)} _spineSet_{name}({entity}, _av); }}";
        }
        else
        {
            if (!(between.StartsWith('[') && between.EndsWith(']')) || between.Length < 3)
                throw new XsError("<spine>", tok.Line, $"remove {name}: a relation is removed by its key, remove {name}[key] from {entity};");
            lowered = $"{SpineRelations.Remove(name)}({entity}, {between[1..^1].Trim()});";
        }
        end = semi;
        return true;
    }

    /// <summary>The first <paramref name="word"/> at depth 0 from <paramref name="from"/>, before the statement ends; -1 when none.</summary>
    private static int Find(IReadOnlyList<XsToken> tokens, int from, string word)
    {
        int depth = 0;
        for (int i = from; i < tokens.Count; i++)
        {
            if (depth == 0 && tokens[i].Is(word))
                return i;
            if (depth == 0 && tokens[i].Is(";"))
                return -1;
            depth += tokens[i].Is("(") || tokens[i].Is("[") || tokens[i].Is("{") ? 1 : tokens[i].Is(")") || tokens[i].Is("]") || tokens[i].Is("}") ? -1 : 0;
            if (depth < 0)
                return -1;
        }
        return -1;
    }
}
