using System.Text;

namespace XSlang.Compiler;

/// <summary>
/// Bounds checks for the IDE's builds (Docs/xslang/spine.md §12.5): every <c>name[i]</c> on a <c>pool Buffer</c>, an
/// outbox, an inbox or a system's <c>list</c> becomes <c>name[_spineAt(site, i, capacity)]</c>. An index out of range
/// is counted at its site with the first bad index (the backend's header and outbox) and clamped to the last row, so
/// the IDE says the line, a look's pixel turns magenta, and the GPU never reads or writes past the storage. A game's
/// build has none.
/// </summary>
public static class SpineBounds
{
    /// <summary>The call wrapping every checked index.</summary>
    public const string Check = "_spineAt";

    /// <summary>
    /// <paramref name="code"/> (which starts at <paramref name="start"/> in <paramref name="fileText"/>) with every index on
    /// a name in <paramref name="reach"/> (name to capacity expression) checked, each site added to <paramref name="sites"/>.
    /// </summary>
    public static string Rewrite(string code, string fileText, int start, string label, IReadOnlyDictionary<string, string> reach, List<SpineSite> sites)
    {
        if (reach.Count == 0)
            return code;
        return Rewrite(code, 1 + SpineLoopGuards.Count(fileText, 0, start, '\n'), label, reach, sites);
    }

    private static string Rewrite(string code, int firstLine, string label, IReadOnlyDictionary<string, string> reach, List<SpineSite> sites)
    {
        var sb = new StringBuilder();
        int copied = 0, line = firstLine, lineAt = 0;
        for (int i = 0; i < code.Length; i++)
        {
            int skipped = SpineLoopGuards.Skip(code, i);
            if (skipped != i)
            {
                i = skipped - 1;
                continue;
            }
            if (!SpineLoopGuards.WordAt(code, i, out string word))
                continue;
            int end = i + word.Length;
            int open = end;
            while (open < code.Length && code[open] is ' ' or '\t')
                open++;
            if (!reach.TryGetValue(word, out string? capacity) || open >= code.Length || code[open] != '[' || Close(code, open) is not (> 0 and var close))
            {
                i = end - 1;
                continue;
            }

            line += SpineLoopGuards.Count(code, lineAt, i, '\n');
            lineAt = i;
            int site = sites.Count;
            sites.Add(new SpineSite(label, line));
            string inner = Rewrite(code[(open + 1)..close], line, label, reach, sites);
            sb.Append(code, copied, open + 1 - copied);
            sb.Append($"{Check}({site}u, uint({inner.Trim()}), uint({capacity}))");
            copied = close;
            line += SpineLoopGuards.Count(code, open, close, '\n');
            lineAt = close;
            i = close - 1;
        }
        sb.Append(code, copied, code.Length - copied);
        return sb.ToString();
    }

    /// <summary>The <c>]</c> closing the <c>[</c> at <paramref name="open"/>; -1 for none.</summary>
    private static int Close(string code, int open)
    {
        int depth = 0;
        for (int k = open; k < code.Length; k++)
        {
            int skipped = SpineLoopGuards.Skip(code, k);
            if (skipped != k)
            {
                k = skipped - 1;
                continue;
            }
            if (code[k] is '[' or '(')
                depth++;
            else if (code[k] is ']' or ')' && --depth == 0)
                return code[k] == ']' ? k : -1;
        }
        return -1;
    }
}
