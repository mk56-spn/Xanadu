using System.Collections.Generic;
using System.Text;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Hoists <c>groupshared</c> declarations out of a system's body to file scope, renaming each to a system-scoped name
/// so it cannot clash with a function or constant of the same name, while keeping its <c>#line</c> and body line count.
/// </summary>
internal static class SpineGroupShared
{
    public static (string Hoisted, string Body) Hoist(SpineDoll1System sys)
    {
        string raw = sys.BodyText;
        if (!raw.Contains("groupshared", StringComparison.Ordinal))
            return ("", raw);

        List<XsToken> tokens = Lexer.Read(raw, sys.SourceLabel);
        var hoisted = new StringBuilder();
        var body = new StringBuilder(raw.Length);
        Dictionary<string, string> renames = new(StringComparer.Ordinal);
        int pos = 0, index = 0;

        for (int k = 0; k < tokens.Count; k++)
        {
            if (!tokens[k].Is("groupshared"))
                continue;
            int semi = k + 1;
            while (semi < tokens.Count && !tokens[semi].Is(";"))
                semi++;
            if (semi >= tokens.Count)
                break;

            int declStart = tokens[k].Start;
            int declEnd = tokens[semi].End;
            body.Append(raw, pos, declStart - pos);
            int newlines = CountNewlines(raw, declStart, declEnd);
            for (int n = 0; n < newlines; n++)
                body.Append('\n');

            string decl = raw[declStart..declEnd];
            List<(int Start, int End, string Replacement)> declEdits = [];
            foreach (int nameIdx in DeclaredNames(tokens, k + 1, semi))
            {
                string original = tokens[nameIdx].Text;
                string renamed = $"_spineGs_{sys.Name}_{index++}_{original}";
                renames[original] = renamed;
                declEdits.Add((tokens[nameIdx].Start - declStart, tokens[nameIdx].End - declStart, renamed));
            }

            string rewrittenDecl = ApplyEdits(decl, declEdits);
            int line = SpineLines.At(tokens[k], sys.BodyLine);
            hoisted.AppendLine(SpineLines.Mark(sys.SourceLabel, line, rewrittenDecl));

            pos = declEnd;
            k = semi;
        }

        body.Append(raw, pos, raw.Length - pos);
        string bodyText = body.ToString();
        if (renames.Count == 0)
            return (hoisted.ToString(), bodyText);

        return (hoisted.ToString(), RenameInBody(bodyText, sys.SourceLabel, renames));
    }

    private static List<int> DeclaredNames(List<XsToken> tokens, int from, int semi)
    {
        // Skip type (word, optional template <...>, optional .word)
        int i = from;
        if (i < semi && tokens[i].IsWord)
            i++;
        if (i < semi && tokens[i].Is("<"))
        {
            int d = 1;
            for (i++; i < semi && d > 0; i++)
                d += tokens[i].Is("<") ? 1 : tokens[i].Is(">") ? -1 : 0;
        }
        List<int> names = [];
        int depth = 0;
        bool expectName = true;
        for (; i < semi; i++)
        {
            if (tokens[i].Is("[") || tokens[i].Is("(") || tokens[i].Is("{")) { depth++; continue; }
            if (tokens[i].Is("]") || tokens[i].Is(")") || tokens[i].Is("}")) { depth = Math.Max(0, depth - 1); continue; }
            if (depth == 0 && tokens[i].Is(",")) { expectName = true; continue; }
            if (depth == 0 && expectName && tokens[i].IsWord)
            {
                names.Add(i);
                expectName = false;
            }
        }
        return names;
    }

    private static string RenameInBody(string body, string label, Dictionary<string, string> renames)
    {
        List<XsToken> tokens = Lexer.Read(body, label);
        List<(int Start, int End, string Replacement)> edits = [];
        for (int k = 0; k < tokens.Count; k++)
        {
            XsToken tok = tokens[k];
            if (!tok.IsWord || !renames.TryGetValue(tok.Text, out string? renamed))
                continue;
            if (k > 0 && (tokens[k - 1].Is(".") || tokens[k - 1].Is("->")))
                continue;
            edits.Add((tok.Start, tok.End, renamed));
        }
        return edits.Count == 0 ? body : ApplyEdits(body, edits);
    }

    private static string ApplyEdits(string text, List<(int Start, int End, string Replacement)> edits)
    {
        var sb = new StringBuilder(text.Length + 64);
        int at = 0;
        foreach ((int start, int end, string replacement) in edits)
        {
            sb.Append(text, at, start - at).Append(replacement);
            at = end;
        }
        sb.Append(text, at, text.Length - at);
        return sb.ToString();
    }

    private static int CountNewlines(string text, int start, int end)
    {
        int count = 0;
        for (int i = start; i < end; i++)
            if (text[i] == '\n')
                count++;
        return count;
    }
}
