using System;
using System.Collections.Generic;
using XSlang;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Reads a <c>[Saved]</c> component's or relation's fields from its declaration body: each top-level field declaration
/// (<c>type name [= value];</c>), methods skipped. The field's type is the author's type name (<c>uint</c>, <c>float3</c>,
/// <c>Entity</c>, …), which is what a scene file stores beside its value so a load can match it by name after the
/// component's layout changed.
/// </summary>
internal static class SpineSavedFields
{
    /// <summary>The supported saved field types and their canonical word counts in a scene file (<c>Entity</c> stores its target's local id).</summary>
    public static int Words(string type) => type switch
    {
        "bool" or "uint" or "int" or "float" or "Entity" => 1,
        "uint2" or "int2" or "float2" => 2,
        "uint3" or "int3" or "float3" => 3,
        "uint4" or "int4" or "float4" => 4,
        _ => throw new InvalidOperationException($"scene field type {type} isn't supported; a saved field is one number, a 2..4 vector of numbers, bool or Entity"),
    };

    public static bool Supported(string type) =>
        type is "bool" or "uint" or "int" or "float" or "Entity"
            or "uint2" or "int2" or "float2" or "uint3" or "int3" or "float3" or "uint4" or "int4" or "float4";

    /// <summary>The fields of a component/relation body, in declaration order; throws <see cref="XsError"/> on a body that isn't plain fields and methods.</summary>
    public static List<(string Name, string Type)> Read(string body, string label, int line, string kind)
    {
        List<XsToken> tokens = Lexer.Read(body, label);
        List<(string, string)> fields = [];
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
            int count = lhsEnd - start;
            if (count != 2 || !tokens[start].IsWord || !tokens[start + 1].IsWord)
                throw new XsError(label, line, $"{kind}: a saved declaration holds plain fields (type name [= value];) and methods; can't read '{Slice(body, tokens, start, end)}'");
            string type = tokens[start].Text, name = tokens[start + 1].Text;
            if (!Supported(type))
                throw new XsError(label, line, $"{kind}: saved field {name} is {type}; a saved field is one number, a 2..4 vector of numbers, bool or Entity");
            if (fields.Exists(f => f.Item1 == name))
                throw new XsError(label, line, $"{kind}: field {name} is declared twice");
            fields.Add((name, type));
        }
        return fields;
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
