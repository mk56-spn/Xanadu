using System.Collections.Generic;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Ui.Systems.Ui;

/// <summary>
/// Sticky scroll's rule: the headers of the blocks the top line shown sits in, outermost first and at most
/// <see cref="Most"/>, pinned over the top rows (<see cref="TextEditorDrawSystem"/> draws them), and a caret that
/// moved under them scrolled back into sight.
/// </summary>
internal static class StickyHeaders
{
    private const int Most = 2;

    /// <summary>The headers pinned while <paramref name="scroll"/> is the top line shown.</summary>
    public static IReadOnlyList<int> Over(int scroll, TextFolds folds)
    {
        List<int> headers = folds.Enclosing(scroll);
        return headers.Count > Most ? headers[..Most] : headers;
    }

    /// <summary>A caret that just moved under the headers: the code scrolls down until it shows below them.</summary>
    public static void KeepCaretClear(TextEditorLayout layout, TextBuffer buffer, TextFolds folds)
    {
        for (int guard = 0; guard < Most * 2 && layout.Scroll > 0 && buffer.Line >= layout.Scroll; guard++)
        {
            int covered = Over(layout.Scroll, folds).Count, row = 0;
            for (int line = layout.Scroll; line < buffer.Line; line = folds.Next(line))
                row++;
            if (row >= covered)
                return;
            layout.Scroll = folds.Previous(layout.Scroll);
        }
    }
}
