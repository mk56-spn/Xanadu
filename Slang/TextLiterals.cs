using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// <c>text("COMBO ")</c> / <c>text("桜ノ雨")</c>, which Slang can't read (a shader has no strings),
/// lowered to the <c>Text</c> it means: its length and its Unicode codepoints. Lines stay put.
/// Any non-ASCII codepoints are recorded so <c>ShaderFont</c> bakes their distance fields on demand.
/// </summary>
public static partial class TextLiterals
{
    /// <summary>What a <c>Text</c> holds (<c>xanadu.text</c>).</summary>
    private const int Most = 20;

    private static readonly object Gate = new();
    private static readonly HashSet<int> Seen = [];
    private static readonly List<int> Extras = [];

    /// <summary>How many non-ASCII codepoints have been seen across lowered shaders so far.</summary>
    public static int ExtraCount
    {
        get { lock (Gate) return Extras.Count; }
    }

    /// <summary>Copies every extra codepoint from <paramref name="from"/> onward into <paramref name="into"/>.</summary>
    public static void CopyExtras(int from, List<int> into)
    {
        lock (Gate)
        {
            for (int i = from; i < Extras.Count; i++)
                into.Add(Extras[i]);
        }
    }

    /// <summary>Records a non-ASCII codepoint so the host bakes its glyph field.</summary>
    public static void Record(int codepoint)
    {
        if (codepoint <= 126)
            return;
        lock (Gate)
        {
            if (Seen.Add(codepoint))
                Extras.Add(codepoint);
        }
    }

    [GeneratedRegex("""(?<![\w.])text\s*\(\s*(?=")""")]
    private static partial Regex Opening();

    [GeneratedRegex("""\G"(?<text>(?:\\["\\]|[^"\\\n])*)"\s*\)""")]
    private static partial Regex Rest();

    /// <summary>The source with every literal written as its packed value; a bad one throws, worded as Slang's errors are.</summary>
    public static string Lower(string name, string source)
    {
        if (!source.Contains('"'))
            return source;
        var lowered = new StringBuilder();
        int at = 0;
        foreach (Match open in Opening().Matches(BuildText.Blank(source)))
        {
            Match rest = Rest().Match(source, open.Index + open.Length);
            if (!rest.Success)
                throw Problem(name, source, open.Index, "write a text as text(\"...\"): one string on one line, \\\" and \\\\ its only escapes.");
            string written = Regex.Replace(rest.Groups["text"].Value, @"\\(.)", "$1");
            lowered.Append(source, at, open.Index - at).Append(Packed(name, source, open.Index, written));
            at = rest.Index + rest.Length;
        }

        return at == 0 ? source : lowered.Append(source, at, source.Length - at).ToString();
    }

    private static string Packed(string name, string source, int index, string written)
    {
        System.Span<uint> codes = stackalloc uint[Most];
        int count = 0;
        foreach (Rune rune in written.EnumerateRunes())
        {
            if (rune.Value < ' ')
                throw Problem(name, source, index, $"a text holds printable characters; U+{rune.Value:X4} isn't.");
            if (count >= Most)
                throw Problem(name, source, index, $"a text holds {Most} characters; this one has more.");
            codes[count++] = (uint)rune.Value;
            if (rune.Value > '~')
                Record(rune.Value);
        }

        var call = new StringBuilder();
        call.Append("Text.packed(").Append(count).Append("u, { ");
        for (int i = 0; i < Most; i++)
        {
            if (i > 0)
                call.Append(", ");
            call.Append(codes[i]).Append('u');
        }
        return call.Append(" })").ToString();
    }

    private static System.InvalidOperationException Problem(string name, string source, int index, string message) =>
        new($"{SlangShaders.Where(name, source, index)}: error: {message}");
}
