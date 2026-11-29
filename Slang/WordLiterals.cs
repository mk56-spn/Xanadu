using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>A list the host fills with the glyphs of <see cref="Text"/>, shaped at <see cref="Size"/> pixels.</summary>
public sealed record WordList(string Name, string Text, int Size, string Font);

/// <summary>
/// <c>[Words("PLAY", 40)] List&lt;Glyph&gt; play;</c> (xanadu.glyphs), which Slang can't read, lowered to the
/// <c>[Host]</c> list it is; the words go with the build, for the host to shape. Lines stay put.
/// </summary>
public static partial class WordLiterals
{
    [GeneratedRegex("""(?<![\w.])\[\s*Words\s*\(""")]
    private static partial Regex Opening();

    [GeneratedRegex("""\G\s*"(?<text>(?:\\["\\]|[^"\\\n])*)"\s*,\s*(?<size>\d+)\s*(?:,\s*(?<font>regular|bold|mono)\s*)?\)\s*\]\s*(?=List\s*<\s*Glyph\s*>\s*(?<name>\w+)\s*;)""")]
    private static partial Regex Rest();

    public static string Lower(string name, string source, out WordList[] words)
    {
        words = [];
        if (!source.Contains("Words"))
            return source;
        var lowered = new System.Text.StringBuilder();
        var found = new List<WordList>();
        int at = 0;
        foreach (Match open in Opening().Matches(BuildText.Blank(source)))
        {
            Match rest = Rest().Match(source, open.Index + open.Length);
            int size = rest.Success && int.TryParse(rest.Groups["size"].Value, out int said) ? said : 0;
            if (size is < 4 or > 256)
            {
                throw new System.InvalidOperationException(
                    $"{SlangShaders.Where(name, source, open.Index)}: error: write words as [Words(\"PLAY\", 40)] List<Glyph> name; " +
                    "(4 to 256 pixels, then regular, bold or mono if wanted).");
            }

            string written = Regex.Replace(rest.Groups["text"].Value, @"\\(.)", "$1");
            found.Add(new WordList(rest.Groups["name"].Value, written, size, rest.Groups["font"].Value));
            lowered.Append(source, at, open.Index - at).Append("[Host] ").Append('\n', source.AsSpan(open.Index, rest.Index + rest.Length - open.Index).Count('\n'));
            at = rest.Index + rest.Length;
        }

        words = [.. found];
        return at == 0 ? source : lowered.Append(source, at, source.Length - at).ToString();
    }
}
