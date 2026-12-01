using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The quick fixes for the editor's problems (<see cref="SlangFixes"/>): what each listed one offers, and putting one in.</summary>
/// <param name="names">Names the code may use without declaring them.</param>
internal sealed class ProblemFixes(IReadOnlyCollection<string> names)
{
    public List<SlangFix> For(SlangProblem problem, TextBuffer buffer) => SlangFixes.For(problem, buffer.Lines, names);

    /// <summary>Puts the problem's fix of that title into the text, as one undo step; false when it no longer offers it.</summary>
    public bool Apply(SlangProblem problem, string title, TextBuffer buffer, TextHistory history)
    {
        if (For(problem, buffer).Find(fix => fix.Title == title) is not { } found)
            return false;
        history.Hold();
        // From the end back, so earlier places stay where they are.
        foreach (SlangEdit edit in found.Edits.OrderByDescending(edit => edit.Line).ThenByDescending(edit => edit.From))
        {
            if (edit.EndLine >= 0 && edit.EndLine != edit.Line)
            {
                buffer.Place(edit.Line, edit.From);
                buffer.Place(edit.EndLine, edit.To, extend: true);
                buffer.Insert(edit.Text);
            }
            else if (edit.Text.EndsWith('\n'))
            {
                buffer.Place(edit.Line, edit.From);
                buffer.Insert(edit.Text);
            }
            else
            {
                buffer.Edit(edit.Line, edit.From, edit.To, edit.Text);
            }
        }

        history.LetGo();
        return true;
    }
}
