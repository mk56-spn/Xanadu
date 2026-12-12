using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>How much a problem matters: an error stops the build, a warning is likely a mistake, a suggestion only reads better.</summary>
public enum SlangSeverity
{
    Error,
    Warning,
    Suggestion,
}

/// <summary>
/// One complaint from Slang: where (1-based; line 0 when it isn't in the author's code) and what; <see cref="Subject"/> names
/// what it is about when its fix needs the name (the shape XS005 sees worked out twice).
/// </summary>
public readonly record struct SlangProblem(int Line, int Column, string Message, SlangSeverity Severity, SlangRule Rule = SlangRule.None, string? Subject = null);

/// <summary>
/// Reads Slang's diagnostics for code compiled under a <c>#line 1 "label"</c>
/// (what <c>SlangShaders.Wrap</c> does), in both forms it prints:
/// <code>
/// error[E30015]: undefined identifier
///  --> label:4:20
///   |
/// 4 | let c = Circle(radius: 20.0);
///   |                ^^^^^^ undefined identifier 'radius'.
/// </code>
/// and the older one-line <c>label(6): error 10005: newline in literal</c>.
/// </summary>
public static partial class SlangProblems
{
    [GeneratedRegex(@"^(error|warning)\[[^\]]*\]:\s*(.*)$")]
    private static partial Regex Header();

    [GeneratedRegex(@"^\s*-->\s*(.+):(\d+):(\d+)\s*$")]
    private static partial Regex Location();

    [GeneratedRegex(@"^\s*\|\s*\^+\s*(.*)$")]
    private static partial Regex Caret();

    [GeneratedRegex(@"^(.+)\((\d+)\):\s*(error|warning)\s*\d*:\s*(.*)$")]
    private static partial Regex OneLine();

    /// <summary>Every file label the output places a problem in, each once.</summary>
    public static List<string> Labels(string output)
    {
        var labels = new List<string>();
        foreach (string line in output.ReplaceLineEndings("\n").Split('\n'))
        {
            Match at = Location().Match(line) is { Success: true } location ? location : OneLine().Match(line);
            if (at.Success && at.Groups[1].Value.Trim() is { Length: > 0 } label && !labels.Contains(label))
                labels.Add(label);
        }
        return labels;
    }

    /// <param name="code">The code compiled, by line: when given, a missing <c>;</c> is moved back to the line that lacks it.</param>
    public static List<SlangProblem> Parse(string output, string label, IReadOnlyList<string>? code = null)
    {
        var problems = new List<SlangProblem>();
        string[] lines = output.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            Match oneLine = OneLine().Match(lines[i]);
            if (oneLine.Success)
            {
                bool ours = oneLine.Groups[1].Value.Trim() == label;
                problems.Add(new SlangProblem(
                    ours ? int.Parse(oneLine.Groups[2].Value) : 0, 1,
                    oneLine.Groups[4].Value.Trim(), oneLine.Groups[3].Value == "warning" ? SlangSeverity.Warning : SlangSeverity.Error));
                continue;
            }

            Match header = Header().Match(lines[i]);
            if (!header.Success)
                continue;

            string message = header.Groups[2].Value.Trim();
            int line = 0, column = 1;
            // The location and the caret's own wording follow within a few lines.
            for (int j = i + 1; j < Math.Min(lines.Length, i + 8) && !Header().IsMatch(lines[j]); j++)
            {
                Match location = Location().Match(lines[j]);
                if (location.Success && location.Groups[1].Value.Trim() == label)
                {
                    line = int.Parse(location.Groups[2].Value);
                    column = int.Parse(location.Groups[3].Value);
                }

                Match caret = Caret().Match(lines[j]);
                if (caret.Success && caret.Groups[1].Value.Trim().Length > 0)
                    message = caret.Groups[1].Value.Trim();
            }

            problems.Add(new SlangProblem(line, column, Explained(message), header.Groups[1].Value == "warning" ? SlangSeverity.Warning : SlangSeverity.Error, RuleOf(message)));
        }

        if (code is not null)
        {
            for (int i = 0; i < problems.Count; i++)
                problems[i] = MissingSemicolon(problems[i], code);
        }

        // Slang reports some mistakes twice in the two forms; keep the first of each.
        var seen = new HashSet<(int, string)>();
        problems.RemoveAll(problem => !seen.Add((problem.Line, problem.Message)));
        if (problems.Count == 0 && output.Trim().Length > 0)
            problems.Add(new SlangProblem(0, 1, output.Trim().Split('\n')[0], SlangSeverity.Error));
        return problems;
    }

    /// <summary>The mistakes of Slang's that have a fix, by its wording.</summary>
    private static SlangRule RuleOf(string message) =>
        message.StartsWith("undefined identifier", StringComparison.Ordinal) ? SlangRule.Undefined
        : message.EndsWith("expected ';'", StringComparison.Ordinal) ? SlangRule.MissingSemicolon
        : SlangRule.None;

    /// <summary>A vector where one true or false was wanted: <c>if (a != b)</c> on float2s.</summary>
    [GeneratedRegex(@"expected an expression of type 'bool', got 'vector<bool,\s*\d>'")]
    private static partial Regex VectorCondition();

    /// <summary>Slang's wording where it misleads someone coming from GLSL, said plainly.</summary>
    private static string Explained(string message) =>
        VectorCondition().IsMatch(message)
            ? "comparing vectors gives one true or false per component here (GLSL gives one): wrap it in any(…) for \"differ anywhere\" or all(…) for \"equal everywhere\""
            : message;

    /// <summary>
    /// Slang finds a missing ; only at the next token, often lines on. When that token starts its
    /// line, the problem goes to the end of the last line above with code on it (blank and comment
    /// lines skipped), where the ; belongs.
    /// </summary>
    private static SlangProblem MissingSemicolon(SlangProblem problem, IReadOnlyList<string> code)
    {
        if (!problem.Message.EndsWith("expected ';'", StringComparison.Ordinal) || problem.Line < 1 || problem.Line > code.Count)
            return problem;
        string reported = code[problem.Line - 1];
        int column = Math.Clamp(problem.Column - 1, 0, reported.Length);
        if (reported[..column].Trim().Length > 0)
            return problem;

        for (int line = problem.Line - 2; line >= 0; line--)
        {
            string text = code[line];
            int comment = text.IndexOf("//", StringComparison.Ordinal);
            string before = (comment >= 0 ? text[..comment] : text).TrimEnd();
            if (before.Trim().Length == 0)
                continue;
            return problem with { Line = line + 1, Column = before.Length + 1, Message = "missing ';' at the end of this line", Rule = SlangRule.MissingSemicolon };
        }

        return problem;
    }
}
