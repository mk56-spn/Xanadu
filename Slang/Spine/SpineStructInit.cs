using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>A component, relation or event written with its values, <c>Comp(...)</c>, as Slang that fills the local <c>_av</c>.</summary>
internal static class SpineStructInit
{
    private static readonly SearchValues<char> Name = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_");

    /// <summary>
    /// Positional <c>Comp(a, b)</c>, named <c>Comp(field: val, ...)</c>, the two mixed with the
    /// positional ones first, and <c>Comp(= value)</c>, a whole one copied. A field not given has the default its type declares, else 0.
    /// </summary>
    public static string Lower(string typeName, string args)
    {
        if (string.IsNullOrWhiteSpace(args))
            return $"{typeName} _av = {{}};";
        if (args.StartsWith('='))
            return $"{typeName} _av {args};";

        List<string> parts = SplitTopLevelCommas(args);
        int positional = parts.TakeWhile(p => NameEnd(p) < 0).Count();
        if (positional == parts.Count)
            return typeName == DynamicMesh.Name
                ? $"{typeName} _av = {typeName}({args});"
                : $"{typeName} _av = {{ {args} }};";

        var sb = new StringBuilder();
        sb.Append($"{typeName} _av = {{ {string.Join(", ", parts.Take(positional))} }};");
        foreach (string part in parts.Skip(positional))
        {
            int colon = NameEnd(part);
            sb.Append(colon > 0
                ? $" _av.{part[..colon].Trim()} = {part[(colon + 1)..].Trim()};"
                : $" static_assert(false, \"{typeName}: a value without a name comes before the named ones\");");
        }
        return sb.ToString();
    }

    public static List<string> SplitTopLevelCommas(string s)
    {
        List<string> result = [];
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (c == ',' && depth == 0)
            {
                result.Add(s[start..i].Trim());
                start = i + 1;
            }
        }
        if (start < s.Length)
            result.Add(s[start..].Trim());
        return result;
    }

    /// <summary>Where a <c>field: value</c> argument's colon is, or -1: a <c>?:</c>'s comes after more than a name.</summary>
    private static int NameEnd(string argument)
    {
        int colon = argument.IndexOf(':');
        return colon > 0 && argument.AsSpan(0, colon).Trim().IndexOfAnyExcept(Name) < 0 ? colon : -1;
    }
}
