using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// How the code shows its problems: an error or a warning tints its line, underlines the word and puts its message
/// under it; a suggestion is only that word in green dots, its message said in the hover box (Rider's way).
/// </summary>
internal static class ProblemMarks
{
    /// <summary>The mark on a 0-based line: its first error or warning, else its first suggestion; null for none.</summary>
    public static TextLineMark? For(IReadOnlyList<SlangProblem> problems, int line)
    {
        TextLineMark? mark = null;
        foreach (SlangProblem problem in problems)
        {
            if (problem.Line != line + 1 || (mark is not null && problem.Severity == SlangSeverity.Suggestion))
                continue;
            int column = Math.Max(0, problem.Column - 1);
            mark = problem.Severity switch
            {
                SlangSeverity.Suggestion => new TextLineMark(Colors.Transparent, UiRole.Good, column, Dotted: true),
                SlangSeverity.Warning => new TextLineMark(UiCodeRole.WarningLine, UiRole.Warn, column, problem.Message),
                _ => new TextLineMark(UiCodeRole.ErrorLine, UiRole.Bad, column, problem.Message),
            };
            if (problem.Severity != SlangSeverity.Suggestion)
                break;
        }

        return mark;
    }

    /// <summary>The suggestion whose underlined word holds a 0-based place, or null.</summary>
    public static string? SuggestionAt(IReadOnlyList<SlangProblem> problems, TextBuffer buffer, int line, int column)
    {
        foreach (SlangProblem problem in problems)
        {
            if (problem.Severity != SlangSeverity.Suggestion || problem.Line != line + 1)
                continue;
            int start = problem.Column - 1, end = start;
            string text = buffer.Lines[line];
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                end++;
            if (start <= column && column < end)
                return problem.Message;
        }

        return null;
    }
}
