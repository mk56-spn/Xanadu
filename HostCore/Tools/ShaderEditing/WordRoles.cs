using System.Collections.Generic;
using System.Linq;
using XSlang;
using Token = Xanadu.Slang.Token;
using TokenKind = Xanadu.Slang.TokenKind;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What each word of an XSlang file is, read from its analysis (<see cref="Names"/>, its Paint layer): by line, each
/// word's column, text and role. The editor's colours take these over its own guesses.
/// </summary>
internal sealed class WordRoles
{
    public static readonly WordRoles None = new([]);

    private readonly Dictionary<int, List<(int Column, string Text, WordRole Role)>> _lines;

    private WordRoles(Dictionary<int, List<(int, string, WordRole)>> lines) => _lines = lines;

    /// <summary>The roles of the words in the first of the texts read (the one shown).</summary>
    public static WordRoles Of(Names names)
    {
        var found = new Dictionary<int, List<(int, string, WordRole)>>();
        foreach (var (at, text, role) in names.Roles(0))
        {
            if (!found.TryGetValue(at.Line, out var words))
                found[at.Line] = words = [];
            words.Add((at.Column, text, role));
        }

        return new WordRoles(found);
    }

    /// <summary>
    /// <paramref name="tokens"/> of line <paramref name="line"/>, each word the analysis knows in its role's colour. A word
    /// counts only where the line still has that text at that column, so a line being typed keeps its own guesses.
    /// </summary>
    public List<Token> Mark(int line, string text, List<Token> tokens)
    {
        if (!_lines.TryGetValue(line, out var words))
            return tokens;
        for (int i = 0; i < tokens.Count; i++)
        {
            foreach (var (column, word, role) in words)
            {
                if (tokens[i].Start == column && tokens[i].End - tokens[i].Start == word.Length
                    && string.CompareOrdinal(text, column, word, 0, word.Length) == 0)
                    tokens[i] = tokens[i] with { Kind = KindOf(role) };
            }
        }

        return tokens;
    }

    private static TokenKind KindOf(WordRole role) => role switch
    {
        WordRole.Keyword => TokenKind.Keyword,
        WordRole.System => TokenKind.System,
        WordRole.Fragment => TokenKind.Fragment,
        WordRole.Function => TokenKind.Function,
        WordRole.Type => TokenKind.CodeType,
        _ => TokenKind.Variable,
    };
}
