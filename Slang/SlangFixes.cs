using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>Which kind of mistake a problem is, when the editor knows a fix for that kind.</summary>
public enum SlangRule
{
    None,
    WholeDivision,
    Unset,
    MouseAnchor,
    HiddenFunction,
    GridlessBend,
    GriddedGraph,
    MissingSemicolon,
    Undefined,
    SplitToMeshes,
    MeasureOnce,
    EarlyReturn,
    EnumCasesPacked,
}

/// <summary>One replacement (0-based): within a line when <see cref="EndLine"/> is -1, or across lines <see cref="Line"/>..<see cref="EndLine"/>.</summary>
public readonly record struct SlangEdit(int Line, int From, int To, string Text, int EndLine = -1);

/// <summary>A way to put a problem right: what it says, and the edits that do it.</summary>
public sealed record SlangFix(string Title, IReadOnlyList<SlangEdit> Edits);

/// <summary>
/// The fixes for a problem, worked out from the text as it is now: one that no longer finds
/// what it was about (the line has changed since the compile) offers nothing.
/// </summary>
public static partial class SlangFixes
{
    /// <summary>The most names offered for one that isn't declared.</summary>
    private const int Suggestions = 2;

    [GeneratedRegex(@"^(\w+)(\s*/\s*)\w+")]
    private static partial Regex Division();

    [GeneratedRegex(@"\.\s*(anchored|anchor)\s*\(\s*$")]
    private static partial Regex AnchorBefore();

    [GeneratedRegex(@"^\[\s*Grid\s*\([^)]*\)\s*\]\s*")]
    private static partial Regex Grid();

    [GeneratedRegex(@"([A-Za-z_]\w*)\s+(?:[A-Za-z_]\w*\s*,\s*)*$")]
    private static partial Regex TypeBefore();

    [GeneratedRegex(@"^[A-Za-z_]\w*")]
    private static partial Regex Word();

    [GeneratedRegex(@"[A-Za-z_]\w*")]
    private static partial Regex AnyWord();

    /// <param name="problem">A problem with its line and column in <paramref name="lines"/>.</param>
    /// <param name="names">Names the code may use without declaring them, for a misspelt one.</param>
    public static List<SlangFix> For(SlangProblem problem, IReadOnlyList<string> lines, IReadOnlyCollection<string> names)
    {
        int line = problem.Line - 1;
        if (problem.Rule == SlangRule.None || line < 0 || line >= lines.Count)
            return [];
        string text = lines[line];
        int column = Math.Clamp(problem.Column - 1, 0, text.Length);
        string rest = text[column..];
        string word = Word().Match(rest).Value;
        SlangFix Replace(string title, int from, int to, string with) => new(title, [new SlangEdit(line, from, to, with)]);

        switch (problem.Rule)
        {
            case SlangRule.WholeDivision when Division().Match(rest) is { Success: true } division:
                string left = division.Groups[1].Value;
                string whole = char.IsDigit(left[0]) ? left.TrimEnd('u', 'U') + ".0" : $"float({left})";
                return [Replace(whole + division.Value[left.Length..], column, column + left.Length, whole)];
            case SlangRule.Unset when word.Length > 0 && TypeBefore().Match(text[..column]) is { Success: true } type:
                string value = Zero(type.Groups[1].Value);
                return [Replace($"{word} = {value}", column + word.Length, column + word.Length, $" = {value}")];
            case SlangRule.MouseAnchor when word == "mouse" && rest[word.Length..].TrimStart().StartsWith(')') && AnchorBefore().Match(text[..column]) is { Success: true } anchor:
                Group method = anchor.Groups[1];
                string move = method.Value == "anchored" ? "moved" : "move";
                return [Replace($"{move}(mouse)", method.Index, method.Index + method.Length, move)];
            case SlangRule.HiddenFunction when word.Length > 0 && SlangRename.Find(lines, line, column) is { } found:
                string renamed = word + "Value";
                // Not the calls: they mean the function the name was in the way of.
                IEnumerable<(int Line, int Column)> values = found.Places.Where(place => !lines[place.Line][(place.Column + found.Name.Length)..].TrimStart().StartsWith('('));
                return [new SlangFix($"rename to {renamed}", [.. values.Select(place => new SlangEdit(place.Line, place.Column, place.Column + found.Name.Length, renamed))])];
            case SlangRule.GridlessBend when text.IndexOf("ItemVertex", StringComparison.Ordinal) is >= 0 and int header:
                return [Replace("add [Grid(96, 54)]", header, header, "[Grid(96, 54)] ")];
            case SlangRule.GriddedGraph when Grid().Match(rest) is { Success: true } grid:
                return [Replace("take the [Grid] off", column, column + grid.Length, "")];
            case SlangRule.MissingSemicolon:
                return [Replace("add ;", column, column, ";")];
            case SlangRule.Undefined when word.Length > 2:
                List<SlangFix> fixes = [.. Closest(word, lines, names).Select(name => Replace($"change to {name}", column, column + word.Length, name))];
                string library = LibraryImports.Declaring(word);
                if (names.Contains(word) && !lines.Any(other => other.TrimStart().StartsWith($"import {library};", StringComparison.Ordinal)))
                    fixes.Insert(0, new SlangFix($"import {library}", [new SlangEdit(0, 0, 0, $"import {library};\n")]));
                return fixes;
            case SlangRule.SplitToMeshes when SlangMeshSplit.Split(lines) is { } split:
                return [new SlangFix($"split into {split.MeshCount} meshes", [split.Edit])];
            case SlangRule.EarlyReturn when SlangEarlyReturn.Fix(lines, line, column) is { } early:
                return [early];
            case SlangRule.EnumCasesPacked when SlangEnumCases.Fix(lines, line, column) is { } cases:
                return [cases];
            case SlangRule.MeasureOnce when problem.Subject is { } shape && SlangMeasureFix.For(lines, shape, line, column) is { } measure:
                return [measure];
            default:
                return [];
        }
    }

    private static string Zero(string type) => type switch
    {
        "float" or "int" or "uint" or "half" or "double" => "0",
        "bool" => "false",
        "colour" => "colours.transparent",
        _ when Regex.IsMatch(type, @"^(float|int|uint|half)[234]$") => $"{type}(0)",
        _ => "{}",
    };

    /// <summary>The known names nearest a misspelt one: a third of its letters wrong at most.</summary>
    private static IEnumerable<string> Closest(string word, IReadOnlyList<string> lines, IReadOnlyCollection<string> names)
    {
        int allowed = Math.Max(1, word.Length / 3);
        return names.Concat(lines.SelectMany(line => AnyWord().Matches(line).Select(match => match.Value)))
            .Where(name => name != word && Math.Abs(name.Length - word.Length) <= allowed)
            .Distinct(StringComparer.Ordinal)
            .Select(name => (Name: name, Distance: Distance(word, name)))
            .Where(found => found.Distance <= allowed)
            .OrderBy(found => found.Distance).ThenBy(found => found.Name, StringComparer.Ordinal)
            .Take(Suggestions)
            .Select(found => found.Name);
    }

    /// <summary>Edits from one word to another: a letter added, dropped or changed, or two swapped.</summary>
    private static int Distance(string a, string b)
    {
        var cost = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
            cost[i, 0] = i;
        for (int j = 0; j <= b.Length; j++)
            cost[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                int best = Math.Min(Math.Min(cost[i - 1, j], cost[i, j - 1]) + 1, cost[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    best = Math.Min(best, cost[i - 2, j - 2] + 1);
                cost[i, j] = best;
            }
        }

        return cost[a.Length, b.Length];
    }
}
