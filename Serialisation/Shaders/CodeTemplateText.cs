using System.Collections.Generic;
using System.Text;
using Xanadu.Slang;

namespace Xanadu.Serialisation.Shaders;

/// <summary>
/// The shader IDE's live templates file, UTF-8 text a person edits. Outside a template, blank lines and lines starting
/// with <c>#</c> are skipped. A template starts with <c>@template name scope</c> (scope: <c>entry</c>, <c>body</c> or
/// <c>top</c>), then optional <c>header: …</c> (how completion shows it; the body's first line without one) and
/// <c>doc: …</c> lines (one paragraph each), then a line of <c>---</c>; every line after it, up to the next
/// <c>@template</c>, is the body, trailing blank lines dropped. A template that can't be read is left out and said.
/// </summary>
public static class CodeTemplateText
{
    private const string Start = "@template";
    private const string BodyMark = "---";

    public static (List<CodeTemplate> Templates, List<string> Problems) Read(byte[] bytes)
    {
        string[] lines = Encoding.UTF8.GetString(bytes).ReplaceLineEndings("\n").Split('\n');
        var templates = new List<CodeTemplate>();
        var problems = new List<string>();
        for (int i = 0; i < lines.Length;)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                i++;
                continue;
            }

            if (!IsStart(lines[i]))
            {
                problems.Add($"line {i + 1}: expected {Start} name scope");
                i++;
                continue;
            }

            int next = i + 1;
            while (next < lines.Length && !IsStart(lines[next]))
                next++;
            if (One(lines, i, next, problems) is { } template)
                templates.Add(template);
            i = next;
        }

        return (templates, problems);
    }

    private static bool IsStart(string line) => line.StartsWith(Start + " ", StringComparison.Ordinal);

    /// <summary>The template on lines [<paramref name="from"/>, <paramref name="to"/>); null, with the reason added, when it can't be read.</summary>
    private static CodeTemplate? One(string[] lines, int from, int to, List<string> problems)
    {
        string[] words = lines[from][Start.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string where = $"line {from + 1}";
        if (words.Length != 2 || !IsName(words[0]))
        {
            problems.Add($"{where}: expected {Start} name scope");
            return null;
        }

        if (Scope(words[1]) is not { } scope)
        {
            problems.Add($"{where}: {words[1]} isn't a scope (entry, body or top)");
            return null;
        }

        string? header = null;
        var doc = new List<string>();
        int at = from + 1;
        for (; at < to && lines[at].Trim() != BodyMark; at++)
        {
            string line = lines[at].Trim();
            if (line.StartsWith("header:", StringComparison.Ordinal))
                header = line["header:".Length..].Trim();
            else if (line.StartsWith("doc:", StringComparison.Ordinal))
                doc.Add(line["doc:".Length..].Trim());
            else if (line.Length > 0 && !line.StartsWith('#'))
                problems.Add($"line {at + 1}: {words[0]}: expected header:, doc: or {BodyMark}");
        }

        int end = to;
        while (end > at + 1 && lines[end - 1].Trim().Length == 0)
            end--;
        if (at >= to || end <= at + 1)
        {
            problems.Add($"{where}: {words[0]} has no body (it starts after a line of {BodyMark})");
            return null;
        }

        string body = string.Join('\n', lines[(at + 1)..end]);
        return new CodeTemplate(words[0], scope, header ?? lines[at + 1].Trim(), body, doc.Count > 0 ? string.Join('\n', doc) : null);
    }

    private static TemplateScope? Scope(string word) => word switch
    {
        "entry" => TemplateScope.Entry,
        "body" => TemplateScope.Body,
        "top" => TemplateScope.Top,
        _ => null,
    };

    private static bool IsName(string word) =>
        word.Length > 0 && (char.IsLetter(word[0]) || word[0] == '_') && word.AsSpan().IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_") < 0;
}
