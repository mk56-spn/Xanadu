using System.Text;

namespace XSlang.Compiler;

/// <summary>
/// GPU asserts (Docs/xslang/spine.md §12.5): <c>assert(hp >= 0);</c> in a system's or a helper's code. The IDE's builds
/// turn each into <c>_spineAssert(site, condition)</c>, which counts the threads it fails in and keeps the first
/// entity it failed for (the backend's header and outbox); the IDE pauses the run and opens the line. A game's build
/// drops them, condition and all, so an assert costs nothing there and must not do work the code needs.
/// </summary>
public static class SpineAsserts
{
    /// <summary>The call an assert becomes in the IDE's builds.</summary>
    public const string Check = "_spineAssert";

    private const string Word = "assert";

    /// <summary>
    /// <paramref name="code"/> (which starts at <paramref name="start"/> in <paramref name="fileText"/>) with each
    /// assert checked, its site added to <paramref name="sites"/>; with no <paramref name="sites"/> (a game's build),
    /// with each assert gone.
    /// </summary>
    public static string Rewrite(string code, string fileText, int start, string label, List<SpineSite>? sites)
    {
        if (!code.Contains(Word, StringComparison.Ordinal))
            return code;
        List<(int From, int To, string With)> edits = [];
        int line = 1 + SpineLoopGuards.Count(fileText, 0, start, '\n');
        int lineAt = 0;
        for (int i = 0; i < code.Length; i++)
        {
            int skipped = SpineLoopGuards.Skip(code, i);
            if (skipped != i)
            {
                i = skipped - 1;
                continue;
            }
            if (!SpineLoopGuards.WordAt(code, i, out string word) || word != Word)
            {
                if (char.IsLetterOrDigit(code[i]) || code[i] == '_')
                    i = SpineLoopGuards.WordEnd(code, i) - 1;
                continue;
            }

            int open = i + Word.Length;
            while (open < code.Length && char.IsWhiteSpace(code[open]))
                open++;
            int close = open < code.Length && code[open] == '(' ? SpineLoopGuards.Matching(code, open) : -1;
            if (close < 0)
            {
                i += Word.Length - 1;
                continue;
            }

            line += SpineLoopGuards.Count(code, lineAt, i, '\n');
            lineAt = i;
            string condition = code[(open + 1)..close].Trim();
            if (sites is null)
                edits.Add((i, close + 1, ""));
            else
            {
                edits.Add((i, close + 1, $"{Check}({sites.Count}u, bool({condition}))"));
                sites.Add(new SpineSite(label, line));
            }
            i = close;
        }

        var sb = new StringBuilder(code);
        for (int e = edits.Count - 1; e >= 0; e--)
        {
            sb.Remove(edits[e].From, edits[e].To - edits[e].From);
            sb.Insert(edits[e].From, edits[e].With);
        }
        return sb.ToString();
    }
}
