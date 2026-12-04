using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Extract function: whole statements selected in a function become a new function just above it, called where they
/// were. The locals they read from before become its parameters, in the order first used; at most one local they set
/// and the rest of the function reads comes back as its result. Where that can't be done (part of a statement, a
/// <c>return</c> inside, two results, a local whose type isn't written) it says why instead.
/// </summary>
public static partial class SlangExtractFunction
{
    public const string Title = "Extract function";

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Word();

    [GeneratedRegex(@"([A-Za-z_][\w<>]*)\s*(\[[^\]\n]*\])?\s+$")]
    private static partial Regex TypeBefore();

    [GeneratedRegex(@"^(?:-?\d+\.\d*|-?\d*\.\d+)[fF]?$|^-?\d+[fF]$")]
    private static partial Regex FloatLiteral();

    [GeneratedRegex(@"^([A-Za-z_]\w*)\s*\(")]
    private static partial Regex Made();

    /// <summary>The refactor for the statements from <paramref name="from"/> to <paramref name="to"/>, or why there is none.</summary>
    public static (SlangRefactor? Refactor, string? Refused) For(IReadOnlyList<string> lines, (int Line, int Column) from, (int Line, int Column) to)
    {
        var text = new SlangNames(lines);
        string code = text.Code;
        int start = text.Offset(from.Line, from.Column), end = text.Offset(to.Line, to.Column);
        while (start < end && char.IsWhiteSpace(code[start]))
            start++;
        while (end > start && char.IsWhiteSpace(code[end - 1]))
            end--;
        if (start >= end)
            return (null, "Select the statements to extract");
        if (SlangRefactors.Function(text, start) is not { } body || start <= body.Open || end >= body.End)
            return (null, "Select statements inside a function");

        (int startLine, int startColumn) = text.Place(start);
        (int endLine, int endColumn) = text.Place(end);
        int after = SlangRefactors.Skip(code, end);
        if (SlangRefactors.StatementStart(code, body.Open, start) != start || code[end - 1] is not (';' or '}') || !Balanced(code, start, end)
            || code[after..].StartsWith("else", StringComparison.Ordinal)
            || code[text.Offset(startLine, 0)..start].Trim().Length > 0 || code[end..text.Offset(endLine, lines[endLine].Length)].Trim().Length > 0)
            return (null, "Select whole statements, on lines of their own");
        string selected = code[start..end];
        if (Regex.IsMatch(selected, @"\breturn\b"))
            return (null, "The statements return from the function: they can't move out of it");
        if (Regex.IsMatch(selected, @"\b(?:break|continue)\b") && !Regex.IsMatch(selected, @"\b(?:for|while|do|switch)\b"))
            return (null, "The statements leave a loop round them: they can't move out of it");

        // Each local the statements read from before them, and the ones they hand back.
        var parameters = new List<(string Name, int Declared)>();
        var results = new List<(string Name, int Declared, bool Inside)>();
        foreach (string name in Word().Matches(selected).Select(m => m.Value).Distinct())
        {
            List<int> declared = [.. text.Declarations(name).Where(d => d > body.Start && d < body.End)];
            if (declared.Count == 0 || SlangSyntax.IsKeyword(name))
                continue;
            List<int> uses = [.. text.Uses(name).Where(u => u > body.Start && u < body.End && !SlangNames.MemberAt(code, u))];
            List<int> inside = [.. uses.Where(u => u >= start && u < end)];
            if (inside.Count == 0)
                continue;
            int? before = declared.Where(d => d < start).Select(d => (int?)d).LastOrDefault();
            int? within = declared.Where(d => d >= start && d < end).Select(d => (int?)d).FirstOrDefault();
            bool readAfter = uses.Exists(u => u >= end);
            if (before is { } outer && (within is not { } own || inside[0] < own))
            {
                parameters.Add((name, outer));
                if (readAfter && inside.Exists(u => SlangRefactors.Written(code, u, name.Length)))
                    results.Add((name, outer, false));
            }
            else if (within is { } inner && readAfter)
                results.Add((name, inner, true));
        }

        if (results.Count > 1)
            return (null, $"More than one value comes out of them ({string.Join(", ", results.Select(r => r.Name))}): a function returns one");

        var typed = new List<string>();
        foreach ((string name, int declared) in parameters)
        {
            if (TypeOf(code, declared, name) is not { } type)
                return (null, $"The type of {name} isn't written: give it one where it is declared");
            typed.Add($"{type} {name}");
        }

        (string Name, int Declared, bool Inside)? result = results.Count == 1 ? results[0] : null;
        string returns = "void";
        if (result is { } output)
        {
            if (TypeOf(code, output.Declared, output.Name) is not { } type)
                return (null, $"The type of {output.Name} isn't written: give it one where it is declared");
            returns = type;
        }

        string function = SlangRefactors.Unique(text, "extracted");
        string call = $"{function}({string.Join(", ", parameters.Select(p => p.Name))});";
        string indent = new(' ', lines[startLine].Length - lines[startLine].TrimStart().Length);
        string prefix = result switch
        {
            { Inside: true } made => $"{Kept(code, made.Declared) ?? returns} {made.Name} = ",
            { } written => $"{written.Name} = ",
            _ => "",
        };

        // The new function, its body the statements a step in, then the result handed back.
        var source = new List<string> { $"{returns} {function}({string.Join(", ", typed)})", "{" };
        int common = Enumerable.Range(startLine, endLine - startLine + 1).Where(l => lines[l].Trim().Length > 0)
            .Min(l => lines[l].Length - lines[l].TrimStart().Length);
        for (int l = startLine; l <= endLine; l++)
            source.Add(lines[l].Trim().Length == 0 ? "" : "    " + lines[l][common..]);
        if (result is { } back)
            source.Add($"    return {back.Name};");
        source.Add("}");

        int above = Above(lines, text, body);
        bool gap = above > 0 && lines[above - 1].Trim().Length > 0;
        string inserted = (gap ? "\n" : "") + string.Join('\n', source) + "\n\n";
        int shift = inserted.Count(c => c == '\n');
        return (new SlangRefactor(Title,
        [
            new SlangEdit(startLine, 0, lines[endLine].Length, indent + prefix + call, endLine),
            new SlangEdit(above, 0, 0, inserted),
        ], (startLine + shift, indent.Length + prefix.Length + function.Length)), null);
    }

    /// <summary>Whether the braces and brackets of code[start..end) close within it, never closing more than it opened.</summary>
    private static bool Balanced(string code, int start, int end)
    {
        int braces = 0, brackets = 0;
        for (int i = start; i < end; i++)
        {
            char c = code[i];
            braces += c == '{' ? 1 : c == '}' ? -1 : 0;
            brackets += c is '(' or '[' ? 1 : c is ')' or ']' ? -1 : 0;
            if (braces < 0 || brackets < 0)
                return false;
        }

        return braces == 0 && brackets == 0;
    }

    /// <summary>The line the function's own text starts on (its attributes and comments with it): the new function goes there.</summary>
    private static int Above(IReadOnlyList<string> lines, SlangNames text, SlangNames.Block body)
    {
        (int line, int column) = text.Place(body.Start);
        if (lines[line][Math.Min(column, lines[line].Length)..].Trim().Length == 0)
            line++;
        while (line < lines.Count - 1 && lines[line].Trim().Length == 0)
            line++;
        return line;
    }

    /// <summary>The word a declaration was made with (<c>let</c>, <c>var</c>), kept for the call's; null for a typed one.</summary>
    private static string? Kept(string code, int declared) =>
        TypeBefore().Match(code[Math.Max(0, declared - 200)..declared]) is { Success: true } m && m.Groups[1].Value is "let" or "var" ? m.Groups[1].Value : null;

    /// <summary>
    /// The type a local was declared with: the one written in front of it, or for <c>let</c> and <c>var</c> what its value
    /// plainly is (a number, <c>true</c>, a constructor's type); null when that can't be told.
    /// </summary>
    internal static string? TypeOf(string code, int declared, string name)
    {
        if (TypeBefore().Match(code[Math.Max(0, declared - 200)..declared]) is not { Success: true } before)
            return null;
        string word = before.Groups[1].Value;
        if (word is not ("let" or "var"))
            return SlangSyntax.IsKeyword(word) && !SlangSyntax.BuiltInTypes.Contains(word) ? null : word + before.Groups[2].Value;
        int equals = SlangRefactors.Skip(code, declared + name.Length);
        int semicolon = equals < code.Length && code[equals] == '=' ? SlangRefactors.StatementEnd(code, equals + 1) : -1;
        if (semicolon < 0)
            return null;
        string value = code[(equals + 1)..semicolon].Trim();
        if (FloatLiteral().IsMatch(value))
            return "float";
        if (Regex.IsMatch(value, @"^-?\d+$"))
            return "int";
        if (Regex.IsMatch(value, @"^-?\d+[uU]$"))
            return "uint";
        if (value is "true" or "false")
            return "bool";
        if (Made().Match(value) is { Success: true } made && (SlangSyntax.BuiltInTypes.Contains(made.Groups[1].Value) || char.IsUpper(made.Groups[1].Value[0])))
            return made.Groups[1].Value;
        return null;
    }
}
