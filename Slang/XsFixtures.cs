using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// XSlang's fixtures (Docs/xslang/grammar.md, decided 2026-12-05): a hosted stack's inputs written in the stack, so the
/// IDE runs it with no host. A <c>fixture name { … }</c> block holds the uniforms' values (<c>markCount = 40;</c>), the
/// sizes of the lists the host would size or fill (<c>marks[40];</c>), what the host would say about a draw
/// (<c>ordered.copies = 9;</c>, <c>ordered.screen = float2(640, 360);</c>), and systems that fill them. When the IDE asks
/// for one (<see cref="FixtureNodes.Request"/>) it becomes plain XSlang: its systems top-level ones, its values the
/// uniforms' starting values (<c>[Default]</c>), each list it sizes a <c>[Cached]</c> list that size (an inbox or a <c>[Host] list</c>) or a list
/// or outbox that size (<c>list T name[];</c>, <c>outbox T name[];</c>), and any other <c>[Host] list</c> a cached one. Every other fixture is
/// blanked, and unasked all are: the game never compiles them. Lines stay put.
/// </summary>
internal static partial class XsFixtures
{
    /// <summary>The fixtures the XSlang sections of <paramref name="body"/> declare, in order.</summary>
    public static List<StackFixture> Of(string body)
    {
        string code = BuildText.Blank(body);
        return [.. XsStack.Sections(body).SelectMany(section => Declared(code, section))
            .Select(fixture => new StackFixture(fixture.Name, [.. fixture.Sizes.Select(size => (size.Name, size.Value))]))];
    }

    /// <summary>The body with the asked fixture in place of the host and every other fixture blanked.</summary>
    public static string Lower(string body)
    {
        if (!XsStack.Holds(body))
            return body;
        string code = BuildText.Blank(body);
        List<(int Start, int End, string Label)> sections = XsStack.Sections(body);
        List<Fixture> fixtures = [.. sections.SelectMany(section => Declared(code, section))];
        if (fixtures.Count == 0)
            return body;
        Match requested = Requested().Match(code);
        Fixture? picked = requested.Success ? fixtures.FirstOrDefault(f => f.Name == requested.Groups["name"].Value) : null;

        var spans = new List<(int Start, int End, string Text)>();
        foreach (Fixture fixture in fixtures)
        {
            if (fixture != picked)
                spans.Add((fixture.Start, fixture.End, Blank(body[fixture.Start..fixture.End])));
        }

        if (picked is null)
            return BuildText.Replaced(body, spans);

        // The block's own words go; its systems stay where they are, top-level now.
        spans.Add((picked.Start, picked.Open + 1, Blank(body[picked.Start..(picked.Open + 1)])));
        spans.Add((picked.End - 1, picked.End, " "));
        foreach (Setting setting in picked.Values.Concat(picked.Sizes).Concat(picked.Draws))
            spans.Add((setting.Start, setting.End, Blank(body[setting.Start..setting.End])));

        var declared = sections.SelectMany(section => Declarations().Matches(code[section.Start..section.End])
            .Select(match => (Match: match, At: section.Start + match.Index))).ToList();
        foreach (Setting value in picked.Values)
        {
            (Match match, int at) = declared.FirstOrDefault(d => d.Match.Groups["kind"].Value == "uniform" && d.Match.Groups["name"].Value == value.Name);
            if (match is null)
                throw Problem(picked, body, value.Start, $"the fixture {picked.Name} sets {value.Name}, which isn't a uniform");
            // Its starting value as a [Default]: a vector's or colour's constructor gives its numbers.
            string written = Regex.Replace(value.Value, @"\s+", " ");
            Match made = Constructor().Match(written);
            string attributes = Regex.Replace(DefaultAttribute().Replace(match.Groups["attributes"].Value, ""), @"\s+", " ").TrimStart();
            string text = $"{attributes}[Default({(made.Success ? made.Groups["numbers"].Value : written)})] uniform {match.Groups["type"].Value} {value.Name};";
            spans.Add((at, at + match.Length, Kept(text, body[at..(at + match.Length)])));
        }

        foreach ((Match match, int at) in declared.Where(d => d.Match.Groups["kind"].Value != "uniform"))
        {
            string kind = match.Groups["kind"].Value, type = match.Groups["type"].Value, name = match.Groups["name"].Value;
            string? size = picked.Sizes.FirstOrDefault(s => s.Name == name)?.Value;
            bool host = Regex.IsMatch(match.Groups["attributes"].Value, @"\[\s*Host\s*\]");
            string kept = Regex.Replace(HostAttribute().Replace(match.Groups["attributes"].Value, ""), @"\s+", " ").TrimStart();
            string? text = (kind, size) switch
            {
                ("inbox", { } rows) => $"{kept}[Cached] list {type} {name}[{rows}];",
                ("outbox", { } rows) when match.Groups["size"].Success && match.Groups["size"].Value.Trim() == "" => $"outbox {type} {name}[{rows}];",
                ("list", { } rows) when host => $"{kept}[Cached] list {type} {name}[{rows}];",
                ("list", { } rows) when match.Groups["size"].Value.Trim() == "" => $"list {type} {name}[{rows}];",
                ("list", null) when host => $"{kept}[Cached] list {type} {name}[{match.Groups["size"].Value}];",
                (_, null) => null,
                _ => throw Problem(picked, body, picked.Sizes.First(s => s.Name == name).Start,
                    $"the fixture {picked.Name} sizes {name}, which isn't an inbox, a [Host] list or a list or outbox the host sizes"),
            };
            if (text is not null)
                spans.Add((at, at + match.Length, Kept(text, body[at..(at + match.Length)])));
        }

        Draws(picked, body, code, sections, spans);
        if (picked.Sizes.FirstOrDefault(s => !declared.Any(d => d.Match.Groups["kind"].Value != "uniform" && d.Match.Groups["name"].Value == s.Name)) is { } unknown)
            throw Problem(picked, body, unknown.Start, $"the fixture {picked.Name} sizes {unknown.Name}, which the stack doesn't declare");
        return BuildText.Replaced(body, spans);
    }

    /// <summary>
    /// What the host would say about a draw: <c>ordered.copies = 9;</c> turns <c>each i given by host</c> into
    /// <c>each i &lt; 9</c>; <c>ordered.screen = float2(640, 360);</c> marks the system <c>[Fitted(…)]</c>, which places its
    /// corners in a screen that size, fitted onto the item it previews on (<see cref="XsDraws"/>).
    /// </summary>
    private static void Draws(Fixture picked, string body, string code, List<(int Start, int End, string Label)> sections, List<(int Start, int End, string Text)> spans)
    {
        foreach (Setting setting in picked.Draws)
        {
            string draw = setting.Name[..setting.Name.IndexOf('.')];
            Match header = sections.Select(section => (Section: section, Match: DrawHeader(draw).Match(code, section.Start, section.End - section.Start)))
                .FirstOrDefault(found => found.Match.Success).Match
                ?? throw Problem(picked, body, setting.Start, $"the fixture sets {setting.Name}, but the stack has no system {draw}");
            if (setting.Name.EndsWith(".screen", System.StringComparison.Ordinal))
            {
                spans.Add((header.Index, header.Index, $"[Fitted({Regex.Replace(setting.Value, @"\s+", " ")})] "));
                continue;
            }

            Match given = Given().Match(header.Value);
            if (!given.Success)
                throw Problem(picked, body, setting.Start, $"the fixture sets {setting.Name}, but {draw}'s copies aren't given by the host (each i given by host)");
            spans.Add((header.Index + given.Index, header.Index + given.Index + given.Length, $"< ({Regex.Replace(setting.Value, @"\s+", " ")})"));
        }
    }

    /// <summary>A system's header, up to its body's brace.</summary>
    private static Regex DrawHeader(string draw) => new($@"\bsystem\s+{Regex.Escape(draw)}\b[^{{;]*\{{");

    [GeneratedRegex(@"(?<=\beach\s+\w+\s+)given\s+by\s+host\b")]
    private static partial Regex Given();

    /// <summary>A statement of the block: <c>name = value;</c> or <c>name[value];</c>, from its name to past its <c>;</c>.</summary>
    private sealed record Setting(string Name, string Value, int Start, int End);

    private sealed record Fixture(string Name, string Label, int Start, int Open, int End, List<Setting> Values, List<Setting> Sizes, List<Setting> Draws);

    private static IEnumerable<Fixture> Declared(string code, (int Start, int End, string Label) section)
    {
        foreach (Match match in Declaration().Matches(code[section.Start..section.End]))
        {
            int start = section.Start + match.Index, open = start + match.Length - 1, close = BuildText.Matching(code, open);
            if (close < 0 || close >= section.End)
                throw new XsError(section.Label, Line(code, section.Start, start), $"the fixture {match.Groups["name"].Value} has no closing brace");
            var values = new List<Setting>();
            var sizes = new List<Setting>();
            var draws = new List<Setting>();
            int at = open + 1;
            while (true)
            {
                while (at < close && char.IsWhiteSpace(code[at]))
                    at++;
                if (at >= close)
                    break;
                if (Regex.Match(code[at..close], @"^system\b") is { Success: true })
                {
                    // A system: past its body's closing brace.
                    int brace = code.IndexOf('{', at);
                    int end = BuildText.Matching(code, brace);
                    if (brace < 0 || end < 0 || end > close)
                        throw new XsError(section.Label, Line(code, section.Start, at), "a fixture's system needs a body");
                    at = end + 1;
                    continue;
                }

                int semi = code.IndexOf(';', at);
                if (semi < 0 || semi > close)
                    throw new XsError(section.Label, Line(code, section.Start, at), "a fixture holds values (name = v;), sizes (name[n];) and systems");
                string statement = code[at..semi];
                if (DrawSetting().Match(statement) is { Success: true } drawn)
                    draws.Add(new Setting(drawn.Groups["draw"].Value + "." + drawn.Groups["what"].Value, drawn.Groups["value"].Value.Trim(), at, semi + 1));
                else if (Value().Match(statement) is { Success: true } value)
                    values.Add(new Setting(value.Groups["name"].Value, value.Groups["value"].Value.Trim(), at, semi + 1));
                else if (Size().Match(statement) is { Success: true } size)
                    sizes.Add(new Setting(size.Groups["name"].Value, size.Groups["value"].Value.Trim(), at, semi + 1));
                else
                    throw new XsError(section.Label, Line(code, section.Start, at), $"a fixture holds values (name = v;), sizes (name[n];) and systems, not {statement.Trim()}");
                at = semi + 1;
            }

            yield return new Fixture(match.Groups["name"].Value, section.Label, start, open, close + 1, values, sizes, draws);
        }
    }

    private static XsError Problem(Fixture fixture, string body, int at, string message)
    {
        int section = body.LastIndexOf("#line 1 \"", fixture.Start, System.StringComparison.Ordinal);
        int first = body.IndexOf('\n', section) + 1;
        return new XsError(fixture.Label, Line(body, first, at), message);
    }

    private static int Line(string code, int sectionStart, int at) => 1 + code[sectionStart..at].Count(c => c == '\n');

    /// <summary>Spaces in place of every character but newlines.</summary>
    private static string Blank(string text) => Regex.Replace(text, "[^\n]", " ");

    /// <summary>The new text on the old one's first line, padded with its newlines so the lines after stay put.</summary>
    private static string Kept(string text, string old) => text + new string('\n', old.Count(c => c == '\n'));

    [GeneratedRegex(@"(?<=^|\n)[ \t]*fixture\s+(?<name>\w+)\s*\{")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"^(?<draw>\w+)\s*\.\s*(?<what>copies|screen)\s*=(?<value>[^=][\s\S]*)$")]
    private static partial Regex DrawSetting();

    [GeneratedRegex(@"^(?<name>\w+)\s*=(?<value>[^=][\s\S]*)$")]
    private static partial Regex Value();

    [GeneratedRegex(@"^(?<name>\w+)\s*\[(?<value>[\s\S]+)\]\s*$")]
    private static partial Regex Size();

    /// <summary>A top-level declaration a fixture can change: a uniform, an inbox, an outbox or a list.</summary>
    [GeneratedRegex(@"(?<=^|\n)[ \t]*(?<attributes>(?:\[[^\]\n]*\]\s*)*)\b(?<kind>uniform|inbox|outbox|list)\s+(?<type>[\w.<>]+)\s+(?<name>\w+)\s*(?:\[(?<size>[^\]]*)\])?(?<after>[^;{]*);")]
    private static partial Regex Declarations();

    [GeneratedRegex(@"^(?:float|int|uint|colour)[234]?\s*\((?<numbers>.*)\)$")]
    private static partial Regex Constructor();

    [GeneratedRegex(@"\[\s*Default\s*\([^\]\n]*\)\s*\]\s*")]
    private static partial Regex DefaultAttribute();

    [GeneratedRegex(@"\[\s*Host\s*\]\s*")]
    private static partial Regex HostAttribute();

    [GeneratedRegex(@"\buniform\s+float4\s+" + FixtureNodes.Prefix + @"(?<name>\w+)\s*;")]
    private static partial Regex Requested();
}
