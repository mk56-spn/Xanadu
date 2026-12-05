using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The XSlang prototype's parser: the ECS declarations (component, tag, group, system) and the draw's
/// corner / raster / fragment parts; everything else is plain Slang, passed through. Jerry-rigged on purpose: a
/// header is read with regular expressions, a body is kept as text.
/// </summary>
internal static partial class XsParser
{
    /// <summary>The first line that makes a stack an XSlang one.</summary>
    public const string Mark = "// xslang";

    public static bool Claims(string text) => text.TrimStart().StartsWith(Mark, StringComparison.Ordinal);

    /// <summary>Parses the editor's composed text: one file, after its <c>#line 1 "label"</c>.</summary>
    public static XsProgram Parse(string composed)
    {
        (string label, string text) = Strip(composed);
        var scan = new XsScanner(text, label);
        var program = new XsProgram { Label = label };
        while (!scan.AtEnd(text.Length))
        {
            int start = scan.Pos;
            switch (scan.PeekWord())
            {
                case "component": scan.Word(); Component(scan, program); break;
                case "tag": scan.Word(); Tags(scan, program); break;
                case "group": scan.Word(); Group(scan, program); break;
                case "inbox" or "outbox": Channel(scan, program, scan.Word() == "inbox"); break;
                case "system": scan.Word(); XsSystemParser.Parse(scan, program, start); break;
                // frame and screen are the prototype's own: their declarations are read and left.
                case "resource" or "image": scan.Statement(); break;
                default: Plain(scan, program, start); break;
            }
        }

        foreach (XsSystem system in program.Systems)
        {
            if (program.Groups.All(group => group.Name != system.Group))
                throw scan.Error(Offset(scan, system.Line), $"no group '{system.Group}' is declared (group {system.Group};)");
        }

        return program;
    }

    /// <summary>The label and the file's own text: the composed <c>#line</c> head and the "(no shade)" tail cut off.</summary>
    private static (string Label, string Text) Strip(string composed)
    {
        Match head = LineDirective().Match(composed);
        if (!head.Success || head.Index != 0)
            return ("xslang", composed);
        string rest = composed[(head.Length + 1)..];
        int tail = rest.IndexOf("\n#line ", StringComparison.Ordinal);
        return (head.Groups["label"].Value, tail < 0 ? rest : rest[..(tail + 1)]);
    }

    private static int Offset(XsScanner scan, int line)
    {
        int at = 0;
        for (int l = 1; l < line && at >= 0; l++)
            at = scan.Text.IndexOf('\n', at) + 1;
        return Math.Max(0, at);
    }

    private static void Component(XsScanner scan, XsProgram program)
    {
        int at = scan.Pos;
        string name = scan.Word();
        (int start, int end) = scan.Block();
        scan.Accept(';');
        if (program.NextBit > 31)
            throw scan.Error(at, "the prototype holds 31 components and tags at most");
        program.Components.Add(new XsComponent(name, Fields(scan, start, end), program.NextBit++));
    }

    private static void Channel(XsScanner scan, XsProgram program, bool inbox)
    {
        string name = scan.Word();
        (int start, int end) = scan.Block();
        scan.Accept(';');
        program.Channels.Add(new XsChannel(name, Fields(scan, start, end), inbox));
    }

    private static void Tags(XsScanner scan, XsProgram program)
    {
        do
        {
            int at = scan.Pos;
            if (program.NextBit > 31)
                throw scan.Error(at, "the prototype holds 31 components and tags at most");
            program.Tags[scan.Word()] = program.NextBit++;
        }
        while (scan.Accept(','));
        scan.Expect(';');
    }

    private static void Group(XsScanner scan, XsProgram program)
    {
        string name = scan.Word();
        bool once = false;
        while (!scan.Accept(';'))
        {
            string word = scan.Word();
            if (word == "once")
                once = true;
            else if (word == "after")
                scan.Word();    // groups run in the order they are declared
            else
                throw scan.Error(scan.Pos - word.Length, $"a group takes 'once' or 'after', not '{word}'");
        }

        program.Groups.Add(new XsGroup(name, once));
    }

    private static void Plain(XsScanner scan, XsProgram program, int start)
    {
        scan.Statement();
        string text = scan.Text[start..scan.Pos];
        int line = scan.LineAt(start);
        if (StructHead().Match(text) is { Success: true } head)
        {
            int open = text.IndexOf('{'), close = text.LastIndexOf('}');
            program.Structs[head.Groups["name"].Value] = Fields(scan, start + open + 1, start + close);
            if (!text.TrimEnd().EndsWith(';'))
                text += ";";
        }
        else if (ConstHead().Match(text) is { Success: true } constant)
        {
            program.Consts[constant.Groups["name"].Value] = constant.Groups["value"].Value.Trim();
            text = "static " + text;
        }

        program.Plain.Add(new XsCode(text, line));
    }

    /// <summary>The fields between <paramref name="start"/> and <paramref name="end"/>: "type name;" each.</summary>
    private static XsField[] Fields(XsScanner scan, int start, int end)
    {
        string inside = Comment().Replace(scan.Text[start..end], "");
        var fields = new System.Collections.Generic.List<XsField>();
        foreach (string part in inside.Split(';').Select(part => part.Trim()).Where(part => part.Length > 0))
        {
            Match field = FieldLine().Match(part);
            if (!field.Success)
                continue;   // a method or initialiser: plain Slang, no column of its own
            string type = field.Groups["type"].Value;
            int words = Words(type) ?? throw scan.Error(start, $"the prototype stores float, int and uint (and 2-4 vectors of them), not '{type}'");
            fields.Add(new XsField(type, field.Groups["name"].Value, words));
        }

        return [.. fields];
    }

    private static int? Words(string type) => type switch
    {
        "float" or "int" or "uint" => 1,
        "float2" or "int2" or "uint2" => 2,
        "float3" or "int3" or "uint3" => 3,
        "float4" or "int4" or "uint4" => 4,
        _ => null,
    };

    /// <summary>A number, or a constant holding one; null otherwise.</summary>
    public static uint? Number(XsProgram program, string text)
    {
        text = text.Trim().TrimEnd('u', 'U');
        if (program.Consts.TryGetValue(text, out string? value))
            text = value.TrimEnd('u', 'U');
        return uint.TryParse(text, out uint number) ? number : null;
    }

    [GeneratedRegex("^#line 1 \"(?<label>[^\"]*)\"")]
    private static partial Regex LineDirective();

    [GeneratedRegex(@"^\s*struct\s+(?<name>\w+)\s*\{")]
    private static partial Regex StructHead();

    [GeneratedRegex(@"^\s*const\s+\w+\s+(?<name>\w+)\s*=\s*(?<value>[^;]+);")]
    private static partial Regex ConstHead();

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"^(?<type>\w+)\s+(?<name>\w+)$")]
    private static partial Regex FieldLine();
}
