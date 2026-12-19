using System.Collections.Generic;
using XSlang;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// One saved leaf of a component or relation. <paramref name="Name"/> is what a scene file calls it (a struct's field is
/// <c>stats.hp</c>), <paramref name="Type"/> the leaf type it is stored as, <paramref name="Access"/> the Slang that reaches it
/// from the row. An array's elements are the leaf's, one after another: <paramref name="Length"/> is their count as written
/// (a number or a constant; null for a single value) and <c>Access</c> holds <see cref="SpineSavedFields.Element"/> for the index.
/// <paramref name="Enum"/> is the enum the stored number stands for.
/// </summary>
internal sealed record SavedLeaf(string Name, string Type, string Access, string? Length = null, string? Enum = null);

/// <summary>
/// Reads a <c>[Saved]</c> component's or relation's fields from its declaration body: each top-level field declaration
/// (<c>type name [= value];</c> or <c>type name[n];</c>), methods skipped. A field of a program's own struct gives that
/// struct's leaves, and an enum is stored as its number, so a file holds only the types <see cref="SpineSavedTypes"/> lists
/// and a load can match each by name after the component's layout changed.
/// </summary>
internal static class SpineSavedFields
{
    /// <summary>The index variable an array leaf's <see cref="SavedLeaf.Access"/> names.</summary>
    public const string Element = "_el";

    private const int MostNesting = 8;
    private const string Savable = "a saved field is a number (bool, uint, int, float, half), a vector or float matrix of them, an enum, an Entity, a struct of those, or an array of one";

    /// <summary>The leaves of a component/relation body, in declaration order; throws <see cref="XsError"/> on a body that isn't plain fields and methods.</summary>
    public static List<SavedLeaf> Read(string body, string label, int line, string kind, SpineSavedTypes types)
    {
        List<SavedLeaf> leaves = [];
        Flatten(body, "", "", null, 0);
        return leaves;

        void Flatten(string text, string name, string access, string? length, int depth)
        {
            if (depth > MostNesting)
                throw new XsError(label, line, $"{kind}: saved field {name.TrimEnd('.')} nests structs more than {MostNesting} deep");
            foreach ((string type, string field, string? count) in Declarations(text, label, line, kind))
            {
                string at = name + field, reach = access + field;
                if (count is not null && length is not null)
                    throw new XsError(label, line, $"{kind}: saved field {at} is an array inside an array; a saved field has one array at most");
                string? many = length ?? count;
                if (count is not null)
                    reach += $"[{Element}]";
                if (types.Struct(type) is { } inner)
                    Flatten(inner, at + ".", reach + ".", many, depth + 1);
                else if (types.IsEnum(type))
                    leaves.Add(new SavedLeaf(at, "uint", reach, many, type));
                else if (SpineSavedTypes.Words(type) > 0)
                    leaves.Add(new SavedLeaf(at, type, reach, many));
                else
                    throw new XsError(label, line, $"{kind}: saved field {at} is {type}; {Savable}");
            }
        }
    }

    /// <summary>The (type, name, array length) of each field a body declares itself.</summary>
    private static List<(string Type, string Name, string? Length)> Declarations(string body, string label, int line, string kind)
    {
        List<XsToken> tokens = Lexer.Read(body, label);
        List<(string Type, string Name, string? Length)> fields = [];
        int i = 0;
        while (i < tokens.Count)
        {
            while (i < tokens.Count && tokens[i].Is(";")) i++;
            if (i >= tokens.Count) break;
            if (tokens[i].Is("["))
            {
                int depth = 0;
                do
                {
                    depth += tokens[i].Is("[") ? 1 : tokens[i].Is("]") ? -1 : 0;
                    i++;
                }
                while (i < tokens.Count && depth > 0);
                continue;
            }
            int start = i;
            int paren = 0, bracket = 0, brace = 0;
            bool seenEquals = false;
            int semi = -1, end = i;
            while (i < tokens.Count)
            {
                XsToken t = tokens[i];
                bool top = paren == 0 && bracket == 0 && brace == 0;
                if (top && t.Is(";")) { semi = i; end = i; break; }
                if (top && t.Is("=")) seenEquals = true;
                if (top && t.Is("{") && !seenEquals)
                {
                    // A method's or nested type's body: skip it whole.
                    int depth = 1;
                    i++;
                    while (i < tokens.Count && depth > 0)
                    {
                        if (tokens[i].Is("{")) depth++;
                        else if (tokens[i].Is("}")) depth--;
                        i++;
                    }
                    end = -1;
                    break;
                }
                if (t.Is("(")) paren++;
                else if (t.Is(")")) paren--;
                else if (t.Is("[")) bracket++;
                else if (t.Is("]")) bracket--;
                else if (t.Is("{")) brace++;
                else if (t.Is("}")) brace--;
                i++;
            }
            if (end < 0)
                continue;
            if (semi < 0)
                throw new XsError(label, line, $"{kind}: a saved declaration's field or method isn't closed");
            if (HasTopLevel(tokens, start, end, "("))
                continue;
            int eq = FindTopLevel(tokens, start, end, "=");
            int lhsEnd = eq >= 0 ? eq : end;
            if (lhsEnd - start < 2 || !tokens[start].IsWord || !tokens[start + 1].IsWord || Array(body, tokens, start + 2, lhsEnd) is not { } length)
                throw new XsError(label, line, $"{kind}: a saved declaration holds plain fields (type name [= value]; or type name[n];) and methods; can't read '{Slice(body, tokens, start, end)}'");
            string type = tokens[start].Text, name = tokens[start + 1].Text;
            if (fields.Exists(f => f.Name == name))
                throw new XsError(label, line, $"{kind}: field {name} is declared twice");
            fields.Add((type, name, length.Length == 0 ? null : length));
        }
        return fields;
    }

    /// <summary>The length between a declarator's one pair of brackets; empty with none, null when anything else follows the name.</summary>
    private static string? Array(string body, List<XsToken> tokens, int from, int to)
    {
        if (from == to)
            return "";
        if (to - from < 3 || !tokens[from].Is("[") || !tokens[to - 1].Is("]"))
            return null;
        for (int i = from + 1; i < to - 1; i++)
            if (tokens[i].Is("[") || tokens[i].Is("]"))
                return null;
        return body[tokens[from].End..tokens[to - 1].Start].Trim();
    }

    private static bool HasTopLevel(List<XsToken> tokens, int from, int to, string token)
    {
        int depth = 0;
        for (int i = from; i < to; i++)
        {
            XsToken t = tokens[i];
            if (depth == 0 && t.Is(token)) return true;
            if (t.Is("(") || t.Is("[") || t.Is("{")) depth++;
            else if (t.Is(")") || t.Is("]") || t.Is("}")) depth--;
        }
        return false;
    }

    private static int FindTopLevel(List<XsToken> tokens, int from, int to, string token)
    {
        int depth = 0;
        for (int i = from; i < to; i++)
        {
            XsToken t = tokens[i];
            if (depth == 0 && t.Is(token)) return i;
            if (t.Is("(") || t.Is("[") || t.Is("{")) depth++;
            else if (t.Is(")") || t.Is("]") || t.Is("}")) depth--;
        }
        return -1;
    }

    private static string Slice(string body, List<XsToken> tokens, int from, int to)
    {
        int start = tokens[from].Start, end = to > from ? tokens[to - 1].End : start;
        string text = body[start..end].Trim().ReplaceLineEndings(" ");
        return text.Length > 40 ? text[..40] + "…" : text;
    }
}
