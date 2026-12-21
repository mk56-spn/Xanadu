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

    private static readonly HashSet<string> ValueKeywords = new(StringComparer.Ordinal)
    {
        "return", "else", "case", "in", "out", "inout", "do", "throw", "delete", "new", "and", "or", "not", "sizeof", "alignof",
    };

    /// <summary>
    /// <paramref name="code"/> (which starts at <paramref name="start"/> in <paramref name="fileText"/>) with every index on
    /// a name in <paramref name="reach"/> (name to capacity expression) checked, each site added to <paramref name="sites"/>.
    /// </summary>
    public static string Rewrite(string code, string fileText, int start, string label, IReadOnlyDictionary<string, string> reach, List<SpineSite> sites) =>
        Rewrite(code, fileText, start, label, reach, sites, keep: null);

    internal static string Rewrite(string code, string fileText, int start, string label, IReadOnlyDictionary<string, string> reach, List<SpineSite> sites, IReadOnlySet<string>? keep)
    {
        if (reach.Count == 0)
            return code;
        IReadOnlyDictionary<string, string> visible = WithoutShadowed(code, reach, keep);
        if (visible.Count == 0)
            return code;
        return Rewrite(code, 1 + SpineLoopGuards.Count(fileText, 0, start, '\n'), label, visible, sites);
    }

    private static IReadOnlyDictionary<string, string> WithoutShadowed(string code, IReadOnlyDictionary<string, string> reach, IReadOnlySet<string>? keep)
    {
        Dictionary<string, string>? filtered = null;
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
            if (reach.ContainsKey(word) && keep?.Contains(word) != true && IsDeclaration(code, i) && IsLocalBinding(code, end))
            {
                filtered ??= new Dictionary<string, string>(reach, StringComparer.Ordinal);
                filtered.Remove(word);
            }
            i = end - 1;
        }
        return filtered ?? reach;
    }

    private static bool IsLocalBinding(string code, int afterWord)
    {
        int k = afterWord;
        while (k < code.Length && code[k] is ' ' or '\t')
            k++;
        return k < code.Length && code[k] is '=' or ';' or ',' or ')' or '[';
    }

    private static bool IsMemberAccess(string code, int at)
    {
        int k = at - 1;
        while (k >= 0 && code[k] is ' ' or '\t')
            k--;
        return k >= 0 && (code[k] == '.' || (code[k] == '>' && k > 0 && code[k - 1] == '-'));
    }

    private static bool IsDeclaration(string code, int at)
    {
        int k = at - 1;
        while (k >= 0 && code[k] is ' ' or '\t')
            k--;
        if (k < 0)
            return false;
        if (!char.IsLetterOrDigit(code[k]) && code[k] != '_')
            return false;
        int start = k;
        while (start > 0 && (char.IsLetterOrDigit(code[start - 1]) || code[start - 1] == '_'))
            start--;
        if (!char.IsLetter(code[start]) && code[start] != '_')
            return false;
        string prev = code[start..(k + 1)];
        return !ValueKeywords.Contains(prev);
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
            if (!reach.TryGetValue(word, out string? capacity)
                || IsMemberAccess(code, i)
                || IsDeclaration(code, i)
                || open >= code.Length || code[open] != '[' || Close(code, open) is not (> 0 and var close))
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
