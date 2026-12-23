using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One part of a Manual page, in reading order.</summary>
internal abstract record ManualBlock;

/// <summary>A paragraph, which wraps; <c>`code`</c> in it is set as code.</summary>
internal sealed record ManualText(string Text, bool Dim) : ManualBlock;

internal sealed record ManualHeading(string Text) : ManualBlock;

/// <summary>A ruled line: code, and what it means.</summary>
internal sealed record ManualMeaning(string Code, string Text) : ManualBlock;

/// <summary>A program that runs beside its code: <c>Assets/Shaders/Spine/manual/&lt;name&gt;.xs</c>. <paramref name="Drag"/> is the number in it that can be dragged.</summary>
internal sealed record ManualExample(string Name, string Caption, string? Drag) : ManualBlock;

/// <summary>What the compiler says when <paramref name="From"/> in the page's example is <paramref name="To"/> instead.</summary>
internal sealed record ManualMistake(string From, string To, string Message) : ManualBlock;

/// <summary>A page to read next, and why.</summary>
internal sealed record ManualNext(string Page, string Why) : ManualBlock;

/// <summary>
/// A page of the Manual, from <c>Assets/Manual/&lt;name&gt;.md</c>. The first lines are <c>key: value</c> (title, shelf, order, about,
/// find: the words someone who doesn't know its name would look for). Then a paragraph a blank line apart (<c>~</c> before one
/// makes it quiet), and lines that start with <c># </c> a heading, <c>- code | meaning</c>, <c>example: name | caption | number to drag</c>,
/// <c>mistake: from => to</c> with the compiler's words on the next line after <c>&gt; </c>, or <c>next: page | why</c>.
/// </summary>
internal sealed record ManualPage(string Name, string Title, string Shelf, int Order, string About, string Find, IReadOnlyList<ManualBlock> Blocks)
{
    public ManualExample? Example => Blocks.OfType<ManualExample>().FirstOrDefault();

    /// <summary>All its words, for the search.</summary>
    public string Words { get; } = string.Join(' ', Blocks.Select(block => block switch
    {
        ManualText text => text.Text, ManualHeading heading => heading.Text, ManualMeaning meaning => meaning.Code + " " + meaning.Text,
        ManualMistake mistake => mistake.Message, _ => "",
    }));

    public static ManualPage Read(string name, string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        var keys = new Dictionary<string, string>();
        int at = 0;
        for (; at < lines.Length && lines[at].Split(": ", 2) is [var key, var value]; at++)
            keys[key] = value;
        var blocks = new List<ManualBlock>();
        var paragraph = new List<string>();
        void End()
        {
            if (paragraph.Count > 0)
            {
                string words = string.Join(' ', paragraph);
                blocks.Add(words.StartsWith("~ ") ? new ManualText(words[2..], Dim: true) : new ManualText(words, Dim: false));
            }
            paragraph.Clear();
        }
        for (; at < lines.Length; at++)
        {
            string line = lines[at].StartsWith("mistake: ") ? lines[at] : lines[at].TrimEnd();
            if (Special(line, at + 1 < lines.Length ? lines[at + 1] : "") is { } block)
            {
                End();
                blocks.Add(block);
                at += block is ManualMistake ? 1 : 0;
            }
            else if (line.Length == 0)
                End();
            else
                paragraph.Add(line);
        }
        End();
        string Key(string key) => keys.TryGetValue(key, out string? value) ? value : throw new FormatException($"Assets/Manual/{name}.md has no '{key}:' at its top.");
        return new ManualPage(name, Key("title"), Key("shelf"), int.Parse(Key("order")), Key("about"), Key("find"), blocks);
    }

    private static ManualBlock? Special(string line, string after)
    {
        // A mistake can span lines, written \n.
        static string Unescaped(string text) => text.Replace("\\n", "\n");
        string[] Parts(int from) => [.. line[from..].Split(" | ").Select(part => part.Trim())];
        if (line.StartsWith("# "))
            return new ManualHeading(line[2..]);
        if (line.StartsWith("- ") && Parts(2) is [var code, var meaning])
            return new ManualMeaning(code, meaning);
        if (line.StartsWith("example: ") && Parts(9) is { Length: >= 2 } example)
            return new ManualExample(example[0], example[1], example.ElementAtOrDefault(2));
        if (line.StartsWith("next: ") && Parts(6) is [var page, var why])
            return new ManualNext(page, why);
        if (line.StartsWith("mistake: ") && Unescaped(line[9..]).Split(" => ") is [var from, var to] && after.StartsWith("> "))
            return new ManualMistake(from, to, after[2..].Trim());
        return null;
    }
}
