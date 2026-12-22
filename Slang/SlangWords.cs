using System.Collections.Generic;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// What each word of a text is, read from its analysis (<see cref="Names"/>), the library (<see cref="SlangHints"/>) and
/// Slang's own names (<see cref="SlangBuiltIns"/>): an editor's colours take these over a line's own guesses
/// (<see cref="SlangSyntax"/>). A name none of them has is <see cref="TokenKind.Unknown"/>, so no word is left without
/// a meaning or a mistake. Comments that run over lines are here too.
/// </summary>
public sealed class SlangWords
{
    public static readonly SlangWords None = new();

    private readonly Dictionary<int, List<(int Column, string Text, TokenKind Kind)>> _words = [];

    /// <summary>Only a word its line leaves plain takes what it is from here.</summary>
    private bool _fills;

    /// <summary>By line, the columns a comment begun on another line, or left open on this one, covers.</summary>
    private readonly Dictionary<int, List<(int From, int To)>> _comments = [];

    /// <param name="names">The analysis whose first text is the one shown.</param>
    /// <param name="xslang">Whether the text is XSlang, all of whose names the analysis can answer for; in the library's own Slang an unknown name stays plain.</param>
    /// <param name="frames">Whether it is a frame-list program's (<see cref="Spine.SpineOutlines"/> found modules for it).</param>
    public static SlangWords Of(Names names, IReadOnlyList<string> lines, SlangHints hints, bool xslang, bool frames)
    {
        var found = new SlangWords();
        // The library's own Slang keeps its colours: there the analysis only fills in what they leave plain.
        found._fills = !xslang;
        foreach (var (at, text, role) in names.Roles(0))
            found.Add(at, text, KindOf(role));

        foreach (var (at, text, member) in names.Unresolved(0))
        {
            TokenKind? known = member ? null : SlangBuiltIns.KindOf(text, frames) ?? Library(text, hints)
                ?? (!xslang && hints.Members.Contains(text) ? TokenKind.Member : null);
            if (member && !xslang)
                known = TokenKind.Member;
            if (known is null && SlangSyntax.IsKnown(text))
                continue;
            if (known is not null || xslang)
                found.Add(at, text, known ?? TokenKind.Unknown);
        }

        found.FindComments(lines);
        return found;
    }

    /// <summary>
    /// <paramref name="tokens"/> of line <paramref name="line"/>, each word known here as what it is. A word counts only
    /// where the line still has that text at that column, so a line being typed keeps its own guesses.
    /// </summary>
    public List<Token> Mark(int line, string text, List<Token> tokens)
    {
        if (_words.TryGetValue(line, out var words))
        {
            for (int i = 0; i < tokens.Count; i++)
            {
                foreach (var (column, word, kind) in words)
                {
                    if ((!_fills || tokens[i].Kind == TokenKind.Plain) && tokens[i].Start == column && tokens[i].End - tokens[i].Start == word.Length
                        && string.CompareOrdinal(text, column, word, 0, word.Length) == 0)
                        tokens[i] = tokens[i] with { Kind = kind };
                }
            }
        }

        if (_comments.TryGetValue(line, out var comments))
        {
            foreach ((int from, int to) in comments)
            {
                int end = Math.Min(to, text.Length);
                tokens.RemoveAll(token => token.Start >= from && token.Start < end);
                if (from < end)
                    tokens.Add(new Token(from, end, TokenKind.Comment));
            }
        }

        return tokens;
    }

    /// <summary>The name at a place when nothing declares it; null when it means something.</summary>
    public string? UnknownAt(int line, int column)
    {
        if (_words.TryGetValue(line, out var words))
        {
            foreach (var (from, text, kind) in words)
            {
                if (kind == TokenKind.Unknown && from <= column && column < from + text.Length)
                    return text;
            }
        }

        return null;
    }

    private void Add(Place at, string text, TokenKind kind)
    {
        if (!_words.TryGetValue(at.Line, out var words))
            _words[at.Line] = words = [];
        words.Add((at.Column, text, kind));
    }

    private static TokenKind? Library(string name, SlangHints hints) => hints.Types.Contains(name) ? TokenKind.LibraryType
        : hints.Aliases.Contains(name) ? TokenKind.Type
        : hints.Constants.Contains(name) || hints.MemberConstants.Contains(name) ? TokenKind.LibraryConstant
        : hints.Functions.Contains(name) ? TokenKind.Function
        : hints.Namespaces.Contains(name) ? TokenKind.Namespace
        : null;

    /// <summary>The comments <see cref="SlangSyntax"/> can't see a line at a time: each <c>/*</c> closed on a later line.</summary>
    private void FindComments(IReadOnlyList<string> lines)
    {
        bool open = false;
        for (int line = 0; line < lines.Count; line++)
        {
            string text = lines[line];
            for (int at = 0; at < text.Length || open;)
            {
                if (open)
                {
                    int close = text.IndexOf("*/", at, StringComparison.Ordinal), to = close < 0 ? text.Length : close + 2;
                    Cover(line, at, to);
                    open = close < 0;
                    at = to;
                    if (open)
                        break;
                }
                else if (text[at] == '"')
                {
                    for (at++; at < text.Length && text[at] != '"'; at++)
                        at += text[at] == '\\' ? 1 : 0;
                    at++;
                }
                else if (string.CompareOrdinal(text, at, "//", 0, 2) == 0)
                    break;
                else if (string.CompareOrdinal(text, at, "/*", 0, 2) == 0)
                {
                    int close = text.IndexOf("*/", at + 2, StringComparison.Ordinal);
                    open = close < 0;
                    if (open)
                    {
                        Cover(line, at, text.Length);
                        break;
                    }

                    at = close + 2;
                }
                else
                    at++;
            }
        }
    }

    private void Cover(int line, int from, int to)
    {
        if (!_comments.TryGetValue(line, out var covered))
            _comments[line] = covered = [];
        covered.Add((from, to));
    }

    private static TokenKind KindOf(WordRole role) => role switch
    {
        WordRole.Keyword => TokenKind.Keyword,
        WordRole.System => TokenKind.System,
        WordRole.Fragment => TokenKind.Fragment,
        WordRole.Function => TokenKind.Function,
        WordRole.Type => TokenKind.CodeType,
        WordRole.Namespace => TokenKind.Namespace,
        WordRole.Member => TokenKind.Member,
        WordRole.Attribute => TokenKind.Attribute,
        _ => TokenKind.Variable,
    };
}
