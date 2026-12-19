using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// Extract function: whole statements selected in a function become a new function just above it, called where they
/// were. The locals they read from before become its parameters, in the order first used; at most one local they set
/// and the rest of the function reads comes back as its result. Where that can't be done (part of a statement, a
/// <c>return</c> inside, two results, a local whose type isn't written) it says why instead.
/// </summary>
public static class SlangExtractFunction
{
    public const string Title = "Extract function";

    /// <summary>The refactor for the statements from <paramref name="from"/> to <paramref name="to"/>, or why there is none.</summary>
    public static (SlangRefactor? Refactor, string? Refused) For(IReadOnlyList<string> lines, (int Line, int Column) from, (int Line, int Column) to)
    {
        Code text = Code.Of(lines);
        string code = text.Blanked;
        int start = text.Offset(from.Line, from.Column), end = text.Offset(to.Line, to.Column);
        while (start < end && char.IsWhiteSpace(code[start]))
            start++;
        while (end > start && char.IsWhiteSpace(code[end - 1]))
            end--;
        if (start >= end)
            return (null, "Select the statements to extract");
        if (text.Holding(start) is not { } body || start <= body.Open || end >= body.End)
            return (null, "Select statements inside a function");

        (int startLine, int startColumn) = text.Place(start);
        (int endLine, int endColumn) = text.Place(end);
        int after = SlangRefactors.Skip(code, end);
        if (SlangRefactors.StatementStart(code, body.Open, start) != start || code[end - 1] is not (';' or '}') || !Balanced(code, start, end)
            || code[after..].StartsWith("else", StringComparison.Ordinal)
            || code[text.Offset(startLine, 0)..start].Trim().Length > 0 || code[end..text.Offset(endLine, lines[endLine].Length)].Trim().Length > 0)
            return (null, "Select whole statements, on lines of their own");
        HashSet<string> words = [.. Words(text, start, end)];
        if (words.Contains("return"))
            return (null, "The statements return from the function: they can't move out of it");
        if ((words.Contains("break") || words.Contains("continue")) && !words.Overlaps(["for", "while", "do", "switch"]))
            return (null, "The statements leave a loop round them: they can't move out of it");

        // Each local the statements read from before them, and the ones they hand back.
        var parameters = new List<Variable>();
        var results = new List<(Variable Local, bool Inside)>();
        foreach (Variable local in text.VariablesIn(start, end).Where(local => local.Declared > body.Start && local.Declared < body.End))
        {
            bool readAfter = local.Uses.Any(u => u >= end);
            if (local.Declared < start)
            {
                if (!local.Uses.Any(u => u >= start && u < end))
                    continue;
                parameters.Add(local);
                if (readAfter && local.Uses.Any(u => u >= start && u < end && SlangRefactors.Written(code, u, local.Name.Length)))
                    results.Add((local, false));
            }
            else if (local.Declared < end && readAfter)
                results.Add((local, true));
        }

        if (results.Count > 1)
            return (null, $"More than one value comes out of them ({string.Join(", ", results.Select(r => r.Local.Name))}): a function returns one");

        var typed = new List<string>();
        foreach (Variable local in parameters)
        {
            if (TypeOf(text, local) is not { } type)
                return (null, $"The type of {local.Name} isn't written: give it one where it is declared");
            typed.Add($"{type} {local.Name}");
        }

        (Variable Local, bool Inside)? result = results.Count == 1 ? results[0] : null;
        string returns = "void";
        if (result is { } output)
        {
            if (TypeOf(text, output.Local) is not { } type)
                return (null, $"The type of {output.Local.Name} isn't written: give it one where it is declared");
            returns = type;
        }

        string function = SlangRefactors.Unique(text, "extracted");
        string call = $"{function}({string.Join(", ", parameters.Select(p => p.Name))});";
        string indent = new(' ', lines[startLine].Length - lines[startLine].TrimStart().Length);
        string prefix = result switch
        {
            { Inside: true } made => $"{(made.Local.Type is "let" or "var" ? made.Local.Type : returns)} {made.Local.Name} = ",
            { } written => $"{written.Local.Name} = ",
            _ => "",
        };

        // The new function, its body the statements a step in, then the result handed back.
        var source = new List<string> { $"{returns} {function}({string.Join(", ", typed)})", "{" };
        int common = Enumerable.Range(startLine, endLine - startLine + 1).Where(l => lines[l].Trim().Length > 0)
            .Min(l => lines[l].Length - lines[l].TrimStart().Length);
        for (int l = startLine; l <= endLine; l++)
            source.Add(lines[l].Trim().Length == 0 ? "" : "    " + lines[l][common..]);
        if (result is { } back)
            source.Add($"    return {back.Local.Name};");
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
    private static int Above(IReadOnlyList<string> lines, Code text, FunctionBody body)
    {
        (int line, int column) = text.Place(body.Start);
        if (lines[line][Math.Min(column, lines[line].Length)..].Trim().Length == 0)
            line++;
        while (line < lines.Count - 1 && lines[line].Trim().Length == 0)
            line++;
        return line;
    }

    /// <summary>The words from <paramref name="start"/> to <paramref name="end"/>.</summary>
    private static IEnumerable<string> Words(Code text, int start, int end) =>
        text.Tokens.Skip(text.TokenAt(start)).TakeWhile(token => token.Start < end).Where(token => token.IsWord).Select(token => token.Text);

    /// <summary>
    /// The type a local was declared with: the one written in front of it, or for <c>let</c> and <c>var</c> what its value
    /// plainly is (a number, <c>true</c>, a constructor's type); null when that can't be told.
    /// </summary>
    internal static string? TypeOf(Code text, Variable local)
    {
        if (local.Type is null)
            return null;
        if (local.Type is not ("let" or "var"))
            return SlangSyntax.IsKeyword(local.Type) && !SlangSyntax.BuiltInTypes.Contains(local.Type) ? null : local.Type;

        // The value's tokens: from past its = to the ;.
        int k = text.TokenAt(local.Declared) + 1;
        if (k >= text.Tokens.Count || !text.Tokens[k].Is("="))
            return null;
        List<XSlang.Token> value = [.. text.Tokens.Skip(k + 1).TakeWhile(token => !token.Is(";"))];
        if (value.Count > 0 && value[0].Is("-"))
            value.RemoveAt(0);
        if (value.Count == 1 && value[0].Kind == XSlang.TokenKind.Number)
            return Number(value[0].Text);
        if (value.Count == 1 && value[0].Text is "true" or "false")
            return "bool";
        if (value.Count > 1 && value[0].IsWord && value[1].Is("(")
            && (SlangSyntax.BuiltInTypes.Contains(value[0].Text) || char.IsUpper(value[0].Text[0])))
            return value[0].Text;
        return null;
    }

    /// <summary>The type a number literal is: <c>uint</c> for a u, <c>float</c> for a point, an exponent or an f, else <c>int</c>.</summary>
    private static string? Number(string literal) =>
        literal.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? (literal.EndsWith('u') || literal.EndsWith('U') ? "uint" : "int")
        : literal.EndsWith('u') || literal.EndsWith('U') ? "uint"
        : literal.IndexOfAny(['.', 'e', 'E', 'f', 'F']) >= 0 ? "float"
        : "int";
}
