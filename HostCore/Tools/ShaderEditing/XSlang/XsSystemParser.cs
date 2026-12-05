using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The XSlang prototype's system parser: a system's header and, for a draw, its three parts.</summary>
internal static partial class XsSystemParser
{
    public static void Parse(XsScanner scan, XsProgram program, int start)
    {
        string name = scan.Word();
        scan.Expect("in");
        string group = scan.Word();
        int headStart = scan.Pos, brace = scan.Find('{');
        // "after X" orders nothing yet: systems run in the order they are written.
        string head = AfterClause().Replace(Comment().Replace(scan.Text[headStart..brace], " "), " ").Trim();
        scan.Pos = brace;
        (int bodyStart, int bodyEnd) = scan.Block();
        var system = new XsSystem { Name = name, Group = group, Domain = XsDomain.Once, Line = scan.LineAt(start) };
        system.Body = new XsCode(scan.Text[bodyStart..bodyEnd], scan.LineAt(bodyStart));

        if (OnceHead().IsMatch(head))
            system.Domain = XsDomain.Once;
        else if (PixelHead().Match(head) is { Success: true } pixel)
        {
            system.Domain = XsDomain.Pixel;
            system.Var = pixel.Groups["var"].Value;
        }
        else if (EntityHead().Match(head) is { Success: true } entity)
        {
            system.Domain = XsDomain.Entity;
            system.Var = entity.Groups["var"].Value;
            system.Params = Params(scan, program, start, entity.Groups["params"].Value);
            string rest = entity.Groups["rest"].Value;
            system.With = Names(WithClause().Match(rest));
            system.Without = Names(WithoutClause().Match(rest));
            foreach (string tag in system.With.Concat(system.Without))
            {
                if (program.BitOf(tag) == 0)
                    throw scan.Error(start, $"'{tag}' is no component or tag");
            }

            if (RasterWord().IsMatch(system.Body.Text))
                Draw(scan, program, system, bodyStart, bodyEnd);
        }
        else if (IndexHead().Match(head) is { Success: true } index)
        {
            system.Domain = XsDomain.Index;
            system.Var = index.Groups["var"].Value;
            string bound = index.Groups["bound"].Value.Trim();
            string? most = index.Groups["max"].Success ? index.Groups["max"].Value : null;
            system.Threads = XsParser.Number(program, most ?? bound)
                ?? throw scan.Error(start, most is null
                    ? $"'{bound}' isn't a number the CPU knows: write 'each {system.Var} < {bound} max N'"
                    : $"'{most}' isn't a number");
            system.Bound = most is null ? null : bound;
        }
        else if (InboxHead().Match(head) is { Success: true } row && program.Channel(row.Groups["inbox"].Value) is { Inbox: true } inbox)
        {
            system.Domain = XsDomain.Inbox;
            system.Channel = inbox.Name;
            system.Var = row.Groups["var"].Value;
            system.Threads = inbox.Capacity;
        }
        else
            throw scan.Error(start, "a system is 'once', 'each <Inbox> row', 'each i < N [max M]', 'each entity e (…) [with …] [without …]' or 'each pixel p in screen'");

        program.Systems.Add(system);
    }

    private static XsParam[] Params(XsScanner scan, XsProgram program, int at, string text)
    {
        var made = new System.Collections.Generic.List<XsParam>();
        foreach (string part in text.Split(',').Select(part => part.Trim()).Where(part => part.Length > 0))
        {
            Match param = ParamLine().Match(part);
            if (!param.Success)
                throw scan.Error(at, $"'{part}' isn't 'in|out|inout Component name'");
            string type = param.Groups["type"].Value;
            if (program.Component(type) is null)
                throw scan.Error(at, $"'{type}' is no component");
            made.Add(new XsParam(param.Groups["mode"].Success ? param.Groups["mode"].Value : "in", type, param.Groups["name"].Value));
        }

        return [.. made];
    }

    private static string[] Names(Match clause) => clause.Success
        ? [.. clause.Groups["names"].Value.Split(',').Select(name => name.Trim()).Where(name => name.Length > 0)]
        : [];

    /// <summary>
    /// A draw's body: <c>Corner corner(uint k) { … }</c>, then <c>raster N corners of corner as strip|list</c>, then
    /// <c>each fragment Corner f { … }</c>.
    /// </summary>
    private static void Draw(XsScanner scan, XsProgram program, XsSystem system, int start, int end)
    {
        system.Domain = XsDomain.Draw;
        scan.Pos = start;
        system.CornerType = scan.Word();
        string corner = scan.Word();
        scan.Expect('(');
        scan.Expect("uint");
        system.CornerVar = scan.Word();
        scan.Expect(')');
        (int cornerStart, int cornerEnd) = scan.Block();
        system.Corner = new XsCode(scan.Text[cornerStart..cornerEnd], scan.LineAt(cornerStart));

        int rasterAt = scan.Pos;
        scan.Expect("raster");
        string count = scan.Word();
        system.Corners = XsParser.Number(program, count) ?? throw scan.Error(rasterAt, $"'{count}' isn't a number");
        scan.Expect("corners");
        scan.Expect("of");
        if (scan.Word() != corner)
            throw scan.Error(rasterAt, $"raster names the corner function, '{corner}'");
        scan.Expect("as");
        string shape = scan.Word();
        system.Strip = shape switch
        {
            "strip" => true,
            "list" => false,
            _ => throw scan.Error(rasterAt, "corners are rastered 'as strip' or 'as list'"),
        };

        scan.Expect("each");
        scan.Expect("fragment");
        if (scan.Word() != system.CornerType)
            throw scan.Error(scan.Pos, $"a fragment row is a {system.CornerType}, blended across its triangle");
        system.FragmentVar = scan.Word();
        (int fragmentStart, int fragmentEnd) = scan.Block();
        system.Fragment = new XsCode(scan.Text[fragmentStart..fragmentEnd], scan.LineAt(fragmentStart));
        if (!scan.AtEnd(end))
            throw scan.Error(scan.Pos, "a draw ends with its fragment block");
        scan.Pos = end + 1;

        if (!program.Structs.TryGetValue(system.CornerType, out XsField[]? fields))
            throw scan.Error(start, $"'{system.CornerType}' is no struct declared above");
        if (!fields.Any(field => field is { Name: "position", Type: "float4" }))
            throw scan.Error(start, $"{system.CornerType} needs 'float4 position': where the rasterizer puts the corner");
    }

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"\bafter\s+\w+")]
    private static partial Regex AfterClause();

    [GeneratedRegex(@"^once\b")]
    private static partial Regex OnceHead();

    [GeneratedRegex(@"^each\s+pixel\s+(?<var>\w+)\s+in\s+screen\b")]
    private static partial Regex PixelHead();

    [GeneratedRegex(@"^each\s+entity\s+(?<var>\w+)\s*\((?<params>[^)]*)\)(?<rest>.*)$", RegexOptions.Singleline)]
    private static partial Regex EntityHead();

    [GeneratedRegex(@"^each\s+(?<var>\w+)\s*<\s*(?<bound>.+?)(?:\s+max\s+(?<max>\w+))?\s*(?:\b(?:reads|writes|after)\b.*)?$", RegexOptions.Singleline)]
    private static partial Regex IndexHead();

    [GeneratedRegex(@"^each\s+(?<inbox>\w+)\s+(?<var>\w+)\s*(?:\b(?:reads|writes)\b.*)?$", RegexOptions.Singleline)]
    private static partial Regex InboxHead();

    [GeneratedRegex(@"\bwith\s+(?<names>\w+(?:\s*,\s*\w+)*)")]
    private static partial Regex WithClause();

    [GeneratedRegex(@"\bwithout\s+(?<names>\w+(?:\s*,\s*\w+)*)")]
    private static partial Regex WithoutClause();

    [GeneratedRegex(@"^(?:(?<mode>in|out|inout)\s+)?(?<type>\w+)\s+(?<name>\w+)$")]
    private static partial Regex ParamLine();

    [GeneratedRegex(@"\braster\b")]
    private static partial Regex RasterWord();
}
