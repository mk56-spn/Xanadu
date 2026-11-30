using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>A stack's fixture: its name, and the <c>[Host]</c> lists it sizes (list name, size expression).</summary>
public sealed record StackFixture(string Name, IReadOnlyList<(string List, string Size)> Sizes);

/// <summary>
/// Fixtures (Docs/shader-ide.md "Inputs: fixtures and captures"): a hosted stack's inputs written in Slang, so the IDE
/// runs it with no host. A <c>fixture.slang</c> (or <c>fixture_*.slang</c>) in the stack holds
/// <c>[Fixture(list: n, …)] void name() { … }</c> schedules: uniform assignments (<c>markCount = 40;</c>) and calls of
/// the file's own <c>[Pass]</c>es that fill the <c>[Host]</c> lists, and what the host would say about the draws
/// (<see cref="FixtureDraws"/>). When the IDE asks for one (<see cref="Ask"/>),
/// every <c>[Host]</c> list becomes a <c>[Cached]</c> one, sized as the fixture says (1 when it doesn't say and the host
/// would size it), a list the host only sizes takes the fixture's size, its assignments become the uniforms' defaults and its calls run at the start of <c>graph()</c>,
/// where the cache rule (Docs/render-graph.md "Caches") runs them only when stale. Unasked, the fixture files are
/// blanked whole: the game never compiles them. Lines stay put.
/// </summary>
public static partial class FixtureNodes
{
    /// <summary>The uniform the IDE appends to pick a fixture: this, then its name.</summary>
    public const string Prefix = "xanaduFixture_";

    /// <summary><paramref name="source"/> asking for the fixture <paramref name="name"/> (the IDE's compile).</summary>
    public static string Ask(string source, string name) => source + $"\nuniform float4 {Prefix}{name};\n";

    /// <summary>Whether a stack file holds fixtures, by its name.</summary>
    public static bool IsFixtureFile(string file) => FixtureFile().IsMatch(file);

    /// <summary>The fixtures <paramref name="source"/> declares, in order.</summary>
    public static List<StackFixture> Of(string source)
    {
        string code = BuildText.Blank(source);
        return [.. Declared(code).Select(fixture => new StackFixture(fixture.Name, fixture.Sizes))];
    }

    /// <summary>The source with the asked fixture in place of the host, or with every fixture file blanked.</summary>
    public static string Lower(string source)
    {
        string code = BuildText.Blank(source);
        List<Fixture> fixtures = Declared(code);
        Match asked = Asked().Match(code);
        Fixture? picked = asked.Success ? fixtures.FirstOrDefault(f => f.Name == asked.Groups["name"].Value) : null;
        if (picked is null)
        {
            List<(int Start, int End)> files = [.. FileSpans(code)];
            if (files.Count == 0 && fixtures.Count == 0)
                return source;
            IEnumerable<(int Start, int End)> elsewhere = fixtures.Where(f => !files.Any(s => s.Start <= f.Start && f.End <= s.End)).Select(f => (f.Start, f.End));
            return BuildText.Replaced(source, files.Concat(elsewhere).Select(span => (span.Start, span.End, "")));
        }

        Match entry = Entry().Match(code);
        if (!entry.Success)
            throw new BuildProblem(picked.Start, $"the fixture {picked.Name} needs a graph() to run in.");
        int open = code.IndexOf('{', entry.Index + entry.Length);

        var spans = new List<(int Start, int End, string Text)>();
        foreach (Fixture fixture in fixtures)
            spans.Add((fixture.Start, fixture.End, ""));

        // Its body, assignments taken out: they set the uniforms' defaults instead.
        string body = FixtureDraws.Take(code, code[(picked.Body.Start + 1)..(picked.Body.End - 1)], picked.Start, spans, out string generated);
        Dictionary<string, Match> uniforms = Uniform().Matches(code).ToDictionary(m => m.Groups["name"].Value, m => m, System.StringComparer.Ordinal);
        var defaults = new Dictionary<string, string>(System.StringComparer.Ordinal);
        body = Assignment().Replace(body, assignment =>
        {
            string name = assignment.Groups["name"].Value;
            if (!uniforms.ContainsKey(name))
                return assignment.Value;
            defaults[name] = Value(assignment.Groups["value"].Value);
            return new string(' ', assignment.Length);
        });
        spans.Add((open + 1, open + 1, " " + Regex.Replace(body, @"\s+", " ").Trim() + " "));

        foreach ((string name, string value) in defaults)
        {
            Match uniform = uniforms[name];
            string attributes = DefaultAttribute().Replace(uniform.Groups["attributes"].Value, "");
            spans.Add((uniform.Index, uniform.Index + uniform.Length, $"[Default({value})] {attributes}{code[uniform.Groups["rest"].Index..(uniform.Index + uniform.Length)]}"));
        }

        // [Host] lists become cached ones the fixture fills; lists the host would size get the fixture's size.
        var sized = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (Match list in HostList().Matches(code))
        {
            if (InAny(list.Index, picked) || spans.Any(s => s.Start <= list.Index && list.Index < s.End))
                continue;
            string attributes = list.Groups["attributes"].Value, name = list.Groups["name"].Value, rest = code[list.Groups["kind"].Index..(list.Index + list.Length)];
            bool host = HostAttribute().IsMatch(attributes), isList = list.Groups["kind"].Value == "List";
            Match said = SizeAttribute().Match(attributes);
            string? wanted = picked.Sizes.FirstOrDefault(s => s.List == name).Size;
            if (wanted is not null && (host || isList && !said.Success))
                sized.Add(name);
            if (host)
            {
                string size = wanted ?? (said.Success ? said.Groups["size"].Value : "1");
                string kept = SizeAttribute().Replace(HostAttribute().Replace(attributes, ""), "");
                spans.Add((list.Index, list.Index + list.Length, $"[Cached] {(isList ? $"[Size({size})] " : "")}{kept}{rest}"));
            }
            else if (wanted is not null && isList && !said.Success)
                spans.Add((list.Index, list.Index + list.Length, $"[Size({wanted})] {attributes}{rest}"));
        }

        if (picked.Sizes.FirstOrDefault(s => !sized.Contains(s.List)) is { List: { } unknown })
            throw new BuildProblem(picked.Start, $"the fixture {picked.Name} sizes {unknown}, which isn't a list the host sizes or fills.");

        return BuildText.Replaced(source, spans) + generated;
    }

    private static bool InAny(int at, Fixture fixture) => at >= fixture.Start && at < fixture.End;

    /// <summary>A value as <c>[Default]</c> takes it: <c>float4(0, 1, 2, 3)</c> as <c>0, 1, 2, 3</c>.</summary>
    private static string Value(string value)
    {
        Match vector = Vector().Match(value.Trim());
        return vector.Success ? vector.Groups["items"].Value.Trim() : value.Trim();
    }

    private sealed record Fixture(string Name, IReadOnlyList<(string List, string Size)> Sizes, int Start, int End, (int Start, int End) Body);

    private static List<Fixture> Declared(string code)
    {
        var fixtures = new List<Fixture>();
        foreach (Match match in Declaration().Matches(code))
        {
            int open = code.IndexOf('{', match.Index + match.Length);
            int close = BuildText.Matching(code, open);
            if (close < 0)
                continue;
            var sizes = new List<(string, string)>();
            string arguments = match.Groups["arguments"].Value;
            if (arguments.Trim().Length > 0)
            {
                foreach (string argument in BuildText.SplitTop(arguments))
                {
                    int colon = argument.IndexOf(':');
                    if (colon < 0)
                        throw new BuildProblem(match.Index, $"[Fixture] takes the [Host] lists it sizes as list: n, not {argument.Trim()}.");
                    sizes.Add((argument[..colon].Trim(), argument[(colon + 1)..].Trim()));
                }
            }

            fixtures.Add(new Fixture(match.Groups["name"].Value, sizes, match.Index, close + 1, (open, close + 1)));
        }

        return fixtures;
    }

    /// <summary>Each fixture file's text in the composed source: from its <c>#line</c> mark to the next.</summary>
    private static IEnumerable<(int Start, int End)> FileSpans(string code)
    {
        MatchCollection marks = LineMark().Matches(code);
        for (int k = 0; k < marks.Count; k++)
        {
            if (!IsFixtureFile(marks[k].Groups["file"].Value))
                continue;
            int start = marks[k].Index + marks[k].Length;
            yield return (start, k + 1 < marks.Count ? marks[k + 1].Index : code.Length);
        }
    }

    [GeneratedRegex(@"(?:^|/)fixture(?:_\w+)?\.slang$")]
    private static partial Regex FixtureFile();

    [GeneratedRegex("""^#line\s+\d+\s+"(?<file>[^"]*)"[^\n]*\n""", RegexOptions.Multiline)]
    private static partial Regex LineMark();

    [GeneratedRegex(@"\[\s*Fixture\s*(?:\((?<arguments>[^\]]*)\))?\s*\]\s*void\s+(?<name>\w+)\s*\(\s*\)")]
    private static partial Regex Declaration();

    [GeneratedRegex(@"\buniform\s+float4\s+xanaduFixture_(?<name>\w+)\s*;")]
    private static partial Regex Asked();

    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)")]
    private static partial Regex Entry();

    [GeneratedRegex(@"(?<attributes>(?:\[\s*\w+\s*(?:\([^\]]*\))?\s*\]\s*)*)(?<rest>uniform\s+\w+\s+(?<name>\w+)\s*;)")]
    private static partial Regex Uniform();

    [GeneratedRegex(@"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*=(?!=)\s*(?<value>[^;]+);")]
    private static partial Regex Assignment();

    [GeneratedRegex(@"\[\s*Default\s*\([^\]]*\)\s*\]\s*")]
    private static partial Regex DefaultAttribute();

    [GeneratedRegex(@"^\s*(?:float|int|uint)[234]?\s*\((?<items>.*)\)\s*$")]
    private static partial Regex Vector();

    [GeneratedRegex(@"(?<attributes>(?:\[\s*\w+\s*(?:\([^\]]*\))?\s*\]\s*)*)(?:globallycoherent\s+)?\b(?<kind>List|Stored)\s*<[^;>]*>\s*(?<name>\w+)\s*;")]
    private static partial Regex HostList();

    [GeneratedRegex(@"\[\s*Host\s*\]\s*")]
    private static partial Regex HostAttribute();

    [GeneratedRegex(@"\[\s*Size\s*\((?<size>[^\]]*)\)\s*\]\s*")]
    private static partial Regex SizeAttribute();
}
