using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Frame lists in a text (Docs/xslang/frame-lists.md §5.2), for the lint: read off its blanked code, so one half typed is
/// still known for one.
/// </summary>
internal static partial class SlangFrameLists
{
    /// <summary>A function that takes nothing and gives nothing, to its body's brace: what a list's header is.</summary>
    [GeneratedRegex(@"\bvoid\s+[A-Za-z_]\w*\s*\(\s*\)\s*\{", RegexOptions.RightToLeft)]
    private static partial Regex ListHeader();

    /// <summary>Anything a list can't hold: an assignment, a declaration, a command, a jump out, an argument worked out (a list passes only a counter or a literal).</summary>
    [GeneratedRegex(@"(?<![=!<>])=(?!=)|\+\+|--|\bcmd\s*\.|\b(?:return|continue|discard|while|do)\b|(?<=[;{}]\s*)(?!case\b|else\b)[A-Za-z_][\w.]*(?:<[^<>;]*>)?\*?\s+[A-Za-z_]\w*\s*[;,\[]|\([^();]*(?:[+*/%&|<>!?\[]|[\w)]\s*-)[^();]*\)\s*;|\)\s*\)\s*;")]
    private static partial Regex NotInAList();

    /// <summary>A for's header, whose counter a list may declare and step.</summary>
    [GeneratedRegex(@"\bfor\s*\([^()]*\)")]
    private static partial Regex ListLoop();

    /// <summary>Whether the code at <paramref name="at"/> is in a frame list: a <c>void Name()</c> holding nothing a list can't.</summary>
    public static bool Holds(string code, int at)
    {
        if (ListHeader().Match(code[..at]) is not { Success: true } header)
            return false;
        int open = header.Index + header.Length - 1, close = SlangEarlyReturn.Close(code, open, '{', '}');
        return close > at && !NotInAList().IsMatch(ListLoop().Replace(code[open..close], ""));
    }
}
