using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// <c>text("COMBO ")</c>, which Slang can't read (a shader has no strings), lowered to the
/// <c>Text</c> it means: its length and its characters packed four to a uint. Lines stay put.
/// </summary>
public static partial class TextLiterals
{
    /// <summary>What a <c>Text</c> holds (<c>xanadu.text</c>).</summary>
    private const int Most = 20;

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
            if (written.Length > Most)
                throw Problem(name, source, open.Index, $"a text holds {Most} characters; this one has {written.Length}.");
            lowered.Append(source, at, open.Index - at).Append(Packed(name, source, open.Index, written));
            at = rest.Index + rest.Length;
        }

        return at == 0 ? source : lowered.Append(source, at, source.Length - at).ToString();
    }

    private static string Packed(string name, string source, int index, string written)
    {
        System.Span<uint> words = stackalloc uint[Most / 4];
        for (int i = 0; i < written.Length; i++)
        {
            if (written[i] is < ' ' or > '~')
                throw Problem(name, source, index, $"a text holds plain ASCII; '{written[i]}' isn't.");
            words[i / 4] |= (uint)written[i] << (i % 4 * 8);
        }

        return $"Text.packed({written.Length}u, {words[0]}u, {words[1]}u, {words[2]}u, {words[3]}u, {words[4]}u)";
    }

    private static System.InvalidOperationException Problem(string name, string source, int index, string message) =>
        new($"{SlangShaders.Where(name, source, index)}: error: {message}");
}
