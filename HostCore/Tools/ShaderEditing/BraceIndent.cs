using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Where a line of Slang starts: a step per brace open at its start, one fewer when it starts with the closing one,
/// one more for the lone statement under a brace-less if, else, for or while; none worked out inside an open ( or [.
/// The depths are counted once per change of the text.
/// </summary>
internal sealed class BraceIndent
{
    /// <summary>Each line's depth by the braces open at its start, -1 inside an open ( or [ (a continuation, deeper by choice).</summary>
    private int[] _depths = [];
    private int _depthsVersion = -1;

    /// <summary>A step per brace open at the line's start, one fewer when it starts with the closing one.</summary>
    public int? For(TextBuffer buffer, int line, Func<string, List<Token>> tokens)
    {
        if (_depthsVersion != buffer.Version)
        {
            _depthsVersion = buffer.Version;
            _depths = Depths(buffer.Lines, tokens);
        }

        if (line >= _depths.Length || _depths[line] < 0)
            return null;
        string text = buffer.Lines[line].TrimStart();
        int depth = _depths[line] - (text.StartsWith('}') ? 1 : 0);
        // The one statement under a brace-less if, else, for or while sits a step in.
        if (!text.StartsWith('{') && !text.StartsWith('}') && line > 0 && UnbracedBody(buffer.Lines[line - 1]))
            depth++;
        return Math.Max(0, depth) * TextBuffer.Indent;
    }

    private static bool UnbracedBody(string previous)
    {
        string code = previous.Trim();
        int comment = code.IndexOf("//", StringComparison.Ordinal);
        if (comment >= 0)
            code = code[..comment].TrimEnd();
        if (code.EndsWith('{') || code.EndsWith(';') || code.EndsWith('}'))
            return false;
        return code is "else" || code.StartsWith("if ", StringComparison.Ordinal) || code.StartsWith("if(", StringComparison.Ordinal)
               || code.StartsWith("else ", StringComparison.Ordinal) || code.StartsWith("for ", StringComparison.Ordinal)
               || code.StartsWith("for(", StringComparison.Ordinal) || code.StartsWith("while", StringComparison.Ordinal);
    }

    private static int[] Depths(IReadOnlyList<string> lines, Func<string, List<Token>> tokens)
    {
        int[] depths = new int[lines.Count];
        List<Bracket> brackets = SlangBrackets.Find(lines, tokens);
        int next = 0, braces = 0, groups = 0;
        for (int line = 0; line < lines.Count; line++)
        {
            depths[line] = groups > 0 ? -1 : braces;
            for (; next < brackets.Count && brackets[next].Line == line; next++)
            {
                switch (lines[line][brackets[next].Column])
                {
                    case '{': braces++; break;
                    case '}': braces = Math.Max(0, braces - 1); break;
                    case '(' or '[': groups++; break;
                    case ')' or ']': groups = Math.Max(0, groups - 1); break;
                }
            }
        }

        return depths;
    }
}
