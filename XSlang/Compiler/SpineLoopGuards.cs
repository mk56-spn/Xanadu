using System.Text;

namespace XSlang.Compiler;

/// <summary>A place in the code the IDE's builds watch (a guarded loop, an assert): its file and line (from 1).</summary>
public sealed record SpineSite(string Label, int Line);

/// <summary>
/// Loop guards for the IDE's builds: every <c>for</c> and <c>while</c> (a <c>do … while</c> too) in a system's or a
/// helper's code gets its condition led by <c>_spineLoopOk(site)</c>, which spends one of the thread's spins. A thread
/// past its budget leaves every loop it is in, so a loop that never ends can't hang the GPU, and the site it ran out
/// in is told to the IDE (the backend's header and outbox). Loops marked to unroll are left as they are: their counts
/// are fixed. A game's build has no guards.
/// </summary>
public static class SpineLoopGuards
{
    /// <summary>The call leading every guarded condition.</summary>
    public const string Check = "_spineLoopOk";

    /// <summary>
    /// <paramref name="code"/> (which starts at <paramref name="start"/> in <paramref name="fileText"/>) with its loops
    /// guarded, each one's site added to <paramref name="sites"/>, its number the site's index there.
    /// </summary>
    public static string Guard(string code, string fileText, int start, string label, List<SpineSite> sites)
    {
        List<(int From, int To, string With)> edits = [];
        int line = 1 + Count(fileText, 0, start, '\n');
        int lineAt = 0;
        for (int i = 0; i < code.Length; i++)
        {
            int skipped = Skip(code, i);
            if (skipped != i)
            {
                i = skipped - 1;
                continue;
            }
            if (!WordAt(code, i, out string word) || word is not ("for" or "while"))
            {
                if (char.IsLetterOrDigit(code[i]) || code[i] == '_')
                    i = WordEnd(code, i) - 1;
                continue;
            }

            int open = i + word.Length;
            while (open < code.Length && char.IsWhiteSpace(code[open]))
                open++;
            int close = open < code.Length && code[open] == '(' ? Matching(code, open) : -1;
            if (close < 0 || Unrolled(code, i))
            {
                i += word.Length - 1;
                continue;
            }

            line += Count(code, lineAt, i, '\n');
            lineAt = i;
            string inner = code[(open + 1)..close];
            string? guarded = word == "for" ? GuardFor(inner, sites.Count) : $"{Call(sites.Count)} && ({inner.Trim()})";
            if (guarded is not null)
            {
                sites.Add(new SpineSite(label, line));
                edits.Add((open + 1, close, guarded));
            }
            i += word.Length - 1;
        }

        var sb = new StringBuilder(code);
        for (int e = edits.Count - 1; e >= 0; e--)
        {
            sb.Remove(edits[e].From, edits[e].To - edits[e].From);
            sb.Insert(edits[e].From, edits[e].With);
        }
        return sb.ToString();
    }

    private static string Call(int site) => $"{Check}({site}u)";

    /// <summary>A <c>for</c>'s header with its condition guarded; null when it isn't three parts.</summary>
    private static string? GuardFor(string inner, int site)
    {
        List<int> semis = [];
        int depth = 0;
        for (int k = 0; k < inner.Length; k++)
        {
            int skipped = Skip(inner, k);
            if (skipped != k)
            {
                k = skipped - 1;
                continue;
            }
            char c = inner[k];
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']' or '}')
                depth--;
            else if (c == ';' && depth == 0)
                semis.Add(k);
        }
        if (semis.Count != 2)
            return null;
        string condition = inner[(semis[0] + 1)..semis[1]].Trim();
        string guarded = condition.Length == 0 ? Call(site) : $"{Call(site)} && ({condition})";
        return $"{inner[..(semis[0] + 1)]} {guarded}{inner[semis[1]..]}";
    }

    /// <summary>Whether the loop at <paramref name="at"/> follows an attribute asking it to unroll.</summary>
    private static bool Unrolled(string code, int at)
    {
        int k = at - 1;
        while (k >= 0 && char.IsWhiteSpace(code[k]))
            k--;
        if (k < 0 || code[k] != ']')
            return false;
        int open = code.LastIndexOf('[', k);
        return open >= 0 && code[open..k].Contains("unroll", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The whole word starting at <paramref name="at"/>; false when a word doesn't start there.</summary>
    internal static bool WordAt(string code, int at, out string word)
    {
        word = "";
        if (at > 0 && (char.IsLetterOrDigit(code[at - 1]) || code[at - 1] is '_' or '.'))
            return false;
        if (!char.IsLetter(code[at]) && code[at] != '_')
            return false;
        word = code[at..WordEnd(code, at)];
        return true;
    }

    internal static int WordEnd(string code, int at)
    {
        int end = at;
        while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] == '_'))
            end++;
        return end;
    }

    /// <summary>The <c>)</c> closing the <c>(</c> at <paramref name="open"/>; -1 for none.</summary>
    internal static int Matching(string code, int open)
    {
        int depth = 0;
        for (int k = open; k < code.Length; k++)
        {
            int skipped = Skip(code, k);
            if (skipped != k)
            {
                k = skipped - 1;
                continue;
            }
            if (code[k] == '(')
                depth++;
            else if (code[k] == ')' && --depth == 0)
                return k;
        }
        return -1;
    }

    /// <summary>Past a comment or a string starting at <paramref name="at"/>; <paramref name="at"/> when none does.</summary>
    internal static int Skip(string code, int at)
    {
        if (code[at] == '/' && at + 1 < code.Length && code[at + 1] == '/')
        {
            int end = code.IndexOf('\n', at);
            return end < 0 ? code.Length : end;
        }
        if (code[at] == '/' && at + 1 < code.Length && code[at + 1] == '*')
        {
            int end = code.IndexOf("*/", at + 2, StringComparison.Ordinal);
            return end < 0 ? code.Length : end + 2;
        }
        if (code[at] == '"')
        {
            int k = at + 1;
            while (k < code.Length && code[k] != '"')
                k += code[k] == '\\' ? 2 : 1;
            return Math.Min(k + 1, code.Length);
        }
        return at;
    }

    internal static int Count(string text, int from, int to, char c)
    {
        int n = 0;
        for (int k = from; k < to && k < text.Length; k++)
        {
            if (text[k] == c)
                n++;
        }
        return n;
    }
}
