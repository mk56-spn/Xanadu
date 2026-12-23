using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// What code declares its names as, read once: a search of the whole code for each name used costs a long stack a
/// second, after every edit.
/// </summary>
internal sealed partial class SlangDeclaredTypes
{
    private readonly Dictionary<string, List<(int At, string Type)>> _names = new(StringComparer.Ordinal);

    public SlangDeclaredTypes(string code)
    {
        foreach (Match match in TypeThenName().Matches(code))
        {
            string type = match.Groups[1].Value, name = match.Groups[2].Value;
            if (type is "return" or "in" or "out" or "inout" or "const" or "static" or "uniform")
                continue;
            if (!_names.TryGetValue(name, out List<(int, string)>? list))
                _names[name] = list = [];
            list.Add((match.Index, type));
        }
    }

    /// <summary>A name after a type, as a declaration has them: <c>float scale =</c>, <c>Spline s;</c>, a parameter.</summary>
    [GeneratedRegex(@"\b([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\b\s*(?=[=;,)])")]
    private static partial Regex TypeThenName();

    /// <summary>The type a name was last declared with up to <paramref name="at"/>; null when the text doesn't say.</summary>
    public string? TypeOf(string name, int at) =>
        _names.TryGetValue(name, out List<(int At, string Type)>? list) ? list.LastOrDefault(declared => declared.At <= at).Type : null;

    /// <summary>The word (a generic type's '&gt;' counts) before a place, white space between them; empty when there is none.</summary>
    public static ReadOnlySpan<char> WordBefore(string code, int at)
    {
        int end = at;
        while (end > 0 && char.IsWhiteSpace(code[end - 1]))
            end--;
        int start = end;
        while (start > 0 && (char.IsLetterOrDigit(code[start - 1]) || code[start - 1] is '_' or '>'))
            start--;
        return end == at ? default : code.AsSpan(start, end - start);
    }
}
