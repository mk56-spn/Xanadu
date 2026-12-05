using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A list the host fills (ui.glyphs, ui.screen): <c>Words</c> shapes <see cref="Strings"/>, <c>Typeset</c> shapes what
/// the GPU wrote into the list <see cref="Names"/> names first, <c>Screen</c> places a design space on the item.
/// </summary>
public sealed record HostList(string Name, string Kind, string[] Strings, string[] Names, int[] Numbers);

/// <summary>
/// <c>[Words("Play", "Quit", 40, bold, 200)]</c>, <c>[Typeset(score, 24)]</c> and <c>[Screen(960, 540)]</c>, which Slang
/// can't read, lowered to the <c>[Host]</c> list each is (in XSlang, <c>[Words(…)] inbox Glyph name;</c>, the inbox
/// it is already: the attribute goes); what they say goes with the build. Lines stay put.
/// </summary>
public static partial class HostLiterals
{
    [GeneratedRegex("""(?<![\w.])\[\s*(?<kind>Words|Typeset|Screen)\s*\(""")]
    private static partial Regex Opening();

    [GeneratedRegex("""\G\s*(?:"(?<string>(?:\\["\\]|[^"\\\n])*)"|(?<number>\d+)|(?<name>[A-Za-z_]\w*))\s*(?<end>,|\)\s*\]\s*)""")]
    private static partial Regex Argument();

    [GeneratedRegex(@"\G\s*(?:List\s*<\s*\w+\s*>\s*(?<name>\w+)|(?<inbox>inbox)\s+\w+\s+(?<name>\w+))\s*;")]
    private static partial Regex Declared();

    public static string Lower(string name, string source, out HostList[] lists)
    {
        lists = [];
        if (!Opening().IsMatch(source))
            return source;
        var lowered = new System.Text.StringBuilder();
        var found = new List<HostList>();
        int at = 0;
        foreach (Match open in Opening().Matches(BuildText.Blank(source)))
        {
            List<string> strings = [], names = [];
            List<int> numbers = [];
            int end = open.Index + open.Length;
            Match argument;
            do
            {
                argument = Argument().Match(source, end);
                if (!argument.Success)
                    break;
                end += argument.Length;
                if (argument.Groups["string"] is { Success: true } written)
                    strings.Add(Regex.Replace(written.Value, @"\\(.)", "$1"));
                else if (argument.Groups["number"] is { Success: true } number)
                    numbers.Add(int.Parse(number.Value));
                else
                    names.Add(argument.Groups["name"].Value);
            } while (argument.Groups["end"].Value == ",");

            string kind = open.Groups["kind"].Value;
            Match declared = Declared().Match(source, end);
            bool right = argument.Success && declared.Success && kind switch
            {
                "Words" => strings.Count > 0 && numbers.Count is 1 or 2 && numbers[0] is >= 4 and <= 256,
                "Typeset" => names.Count is 1 or 2 && numbers.Count is 1 or 2 && numbers[0] is >= 4 and <= 256,
                _ => numbers.Count == 2,
            };
            if (!right)
            {
                throw new System.InvalidOperationException($"{SlangShaders.Where(name, source, open.Index)}: error: write " + (kind switch
                {
                    "Words" => "[Words(\"Play\", 40)] List<Glyph> name; or inbox Glyph name; (more strings before the size; then regular, bold or mono, and a wrap width, if wanted).",
                    "Typeset" => "[Typeset(characters, 24)] List<Glyph> name; or inbox Glyph name; with characters a [Reported] List<uint> (an outbox) the passes write.",
                    _ => "[Screen(960, 540)] List<Screen> name; or inbox Screen name;",
                }));
            }

            found.Add(new HostList(declared.Groups["name"].Value, kind, [.. strings], [.. names], [.. numbers]));
            lowered.Append(source, at, open.Index - at).Append(declared.Groups["inbox"].Success ? "" : "[Host] ")
                .Append('\n', source.AsSpan(open.Index, end - open.Index).Count('\n'));
            at = end;
        }

        lists = [.. found];
        return at == 0 ? source : lowered.Append(source, at, source.Length - at).ToString();
    }
}
