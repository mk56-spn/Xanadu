using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// What makes a system read like ordinary code where it touches rows other than its own (Docs/shaders.md §21
/// "Systems"): <c>foreach (Row child in children)</c> walks a row's children, and <c>row.Get&lt;T&gt;()</c>,
/// <c>row.Set&lt;T&gt;(value)</c> and <c>row.Has&lt;T&gt;()</c> read, write and test any row's component <c>T</c>, its
/// one list being its column. Each becomes the plain loop or list access on the same line, so lines stay put.
/// </summary>
internal static partial class RowSugar
{
    [GeneratedRegex(@"\bforeach\s*\(\s*Row\s+(?<row>\w+)\s+in\s+(?<of>\w+)\s*\)")]
    private static partial Regex ForEachChild();

    [GeneratedRegex(@"\b(?<row>\w+)\.Get<\s*(?<type>\w+)\s*>\(\s*\)")]
    private static partial Regex Get();

    [GeneratedRegex(@"\b(?<row>\w+)\.Has<\s*(?<type>\w+)\s*>\(\s*\)")]
    private static partial Regex Has();

    /// <summary>To the last <c>);</c> on its line: the value may hold calls of its own.</summary>
    [GeneratedRegex(@"\b(?<row>\w+)\.Set<\s*(?<type>\w+)\s*>\((?<value>.*)\)\s*;")]
    private static partial Regex Set();

    public static string Apply(string text, Dictionary<string, List<string>> lists, BuildSystems.Rows rows)
    {
        text = ForEachChild().Replace(text, match =>
        {
            if (rows.Children is null || rows.Next is null)
                throw new BuildProblem(match.Index, "foreach over children needs [Rows] to name children: and next:.");
            string row = match.Groups["row"].Value;
            return $"for (Row {row} = {rows.Children}({match.Groups["of"].Value}); {row}.index != 0xFFFFFFFFu; {row} = {rows.Next}({row}))";
        });
        text = Set().Replace(text, match => $"{Column(match, lists)}[{match.Groups["row"].Value}.index] = ({match.Groups["value"].Value});");
        text = Get().Replace(text, match => $"{Column(match, lists)}[{match.Groups["row"].Value}.index]");
        return Has().Replace(text, match => $"({Column(match, lists)}[{match.Groups["row"].Value}.index] != 0)");
    }

    private static string Column(Match match, Dictionary<string, List<string>> lists)
    {
        string type = match.Groups["type"].Value;
        return lists.TryGetValue(type, out List<string>? names) && names.Count == 1 ? names[0]
            : throw new BuildProblem(match.Index, names is null
                ? $"{type} has no column: declare a List<{type}>."
                : $"{type} has {names.Count} columns ({string.Join(", ", names)}): a component type names one list.");
    }
}
