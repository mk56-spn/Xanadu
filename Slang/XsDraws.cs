using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xanadu.Core.Rendering;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// A draw (grammar.md §4): a system whose body holds a <c>raster</c>. Its body becomes a namespace at its own lines,
/// its domain's variables that namespace's per-thread statics (set from <c>copy</c> in both stages), its fragment block
/// a function returning what it merges; two wrappers after the closing brace are the draw's vertex and shade entries.
/// Built so far: <c>raster 4 corners of f as strip</c> (the item's quad) merged into <c>frame</c>, copied over a count
/// (<c>each i &lt; n</c>) or a list's rows (<c>each row k (in T r) in list</c>).
/// </summary>
internal static class XsDraws
{
    /// <summary>The draw's text in place of the system, and its pass.</summary>
    /// <param name="targets">The images its fragment merges into; empty when it merges into the frame.</param>
    public static (string Text, BuildPass Pass) Lower(XsFile file, SystemItem system, IReadOnlyList<ListItem> lists, IReadOnlyList<ImageItem> images,
        int start, out string[] targets)
    {
        string label = file.Label;
        string space = $"xanadu_{system.Name}";
        (string statics, string set, string copies) = Domain(file, system, lists);

        List<(Span, string)> swaps = [];
        string? corner = null;
        BlendMode? blend = null;
        List<(string Target, string Value, Span At, string Written)> merges = [];
        bool ordered = false, opaque = false;
        Statement? fragment = null;
        (int Columns, int Rows) cells = (1, 1);
        foreach (Statement statement in system.Statements)
        {
            Span at = new(statement.At.Start - system.Body.Start, statement.At.End - system.Body.Start);
            XSlang.Token[] words = [.. file.Tokens.Where(token => token.Start >= statement.At.Start && token.End <= statement.At.End)];
            switch (statement.Kind)
            {
                case StatementKind.Raster:
                    if (corner is not null)
                        throw new XsError(label, statement.Line, $"{system.Name} rasters twice; a draw has one raster");
                    // ordered: each corner's depth is its z in the slice, 0..1 nearer first, kept exactly.
                    ordered = words[^1].Is("ordered");
                    words = ordered ? words[..^1] : words;
                    if (words is [_, { Text: "grid" }, { Text: "(" }, var across, { Text: "," }, var down, { Text: ")" }, { Text: "of" }, var gridded]
                        && int.TryParse(across.Text, out int columns) && int.TryParse(down.Text, out int rows))
                    {
                        if (columns < 1 || rows < 1 || columns > BuildPasses.MostCells || rows > BuildPasses.MostCells)
                            throw new XsError(label, statement.Line, $"a grid has 1 to {BuildPasses.MostCells} cells a side, not {columns} x {rows}");
                        cells = (columns, rows);
                        corner = gridded.Text;
                    }
                    else if (words is [_, { Text: "4" }, { Text: "corners" }, { Text: "of" }, var of, { Text: "as" }, { Text: "strip" }])
                        corner = of.Text;
                    else
                        throw new XsError(label, statement.Line, "raster 4 corners of f as strip (the item's quad) or raster grid(c, r) of f (the quad cut into c x r cells, numbers) are the rasters built yet");
                    swaps.Add((at, Emit.Blank(statement.At.Of(file.Text))));
                    break;
                case StatementKind.Fragment:
                    fragment = fragment is null ? statement : throw new XsError(label, statement.Line, $"{system.Name} has one each fragment block");
                    break;
                case StatementKind.Merge:
                    BlendMode? said = Merge(file, statement, words, out string target, out string value, out bool solid);
                    opaque |= solid;
                    if (merges.Count > 0 && said != blend)
                        throw new XsError(label, statement.Line, $"a draw blends one way: every merge of {system.Name} says the same blend");
                    if (merges.Exists(merge => merge.Target == target))
                        throw new XsError(label, statement.Line, $"{system.Name} merges into {target} twice; once a fragment");
                    blend = said;
                    merges.Add((target, value, at, statement.At.Of(file.Text)));
                    break;
                default:
                    throw new XsError(label, statement.Line, $"a draw's body holds raster, each fragment and merge; {statement.Kind.ToString().ToLowerInvariant()} isn't built in one yet");
            }
        }

        if (merges.Count == 0 || fragment is null)
            throw new XsError(label, system.Line, $"{system.Name} merges nothing: its each fragment block says merge colour into frame;");
        bool toFrame = merges[0].Target == "frame";
        if (toFrame && merges.Count > 1 || !toFrame && merges.Exists(merge => merge.Target == "frame"))
            throw new XsError(label, system.Line, $"{system.Name} merges one colour into frame, or into images of the stack, not both");

        // Into images: the fragment fills a struct, a field an image, and returns it.
        targets = toFrame ? [] : [.. merges.Select(merge => merge.Target)];
        var outputs = new List<DrawOutput>();
        var fields = new StringBuilder();
        foreach ((string target, string value, Span at, string written) in merges)
        {
            if (toFrame)
            {
                swaps.Add((at, $"return ({value});" + Emit.Blank(written)));
                outputs.Add(new DrawOutput(null, "float4"));
                continue;
            }

            ImageItem image = images.FirstOrDefault(declared => declared.Name == target)
                ?? throw new XsError(label, system.Line, $"{system.Name} merges into {target}, which isn't frame or an image of the stack");
            fields.Append($" {image.Type} {target};");
            outputs.Add(new DrawOutput(target, image.Type));
            swaps.Add((at, $"xanaduOut.{target} = ({value});" + Emit.Blank(written)));
        }

        string returns = toFrame ? "float4" : "XanaduOut";
        swaps.Add(Fragment(file, system, fragment, "xanaduFragment", toFrame ? "" : " XanaduOut xanaduOut;", returns));
        if (!toFrame)
        {
            Span inside = Inside(file, fragment);
            swaps.Add((new Span(inside.End - system.Body.Start, inside.End + 1 - system.Body.Start), "return xanaduOut; }"));
        }

        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        string item = "struct XanaduItem { ItemVertex v; ItemVertex corner(uint k) { return v; } }; static XanaduItem item;";
        string outStruct = toFrame ? "" : $"struct XanaduOut {{{fields} }};";
        var text = new StringBuilder($"namespace {space}").Append(Emit.Blank(header)).Append($"{{ {item} {outStruct} {statics}")
            .Append(Emit.Replaced(system.Body.Of(file.Text), swaps))
            .Append($"void xanaduSet() {{ {set} }} }}")
            // The corner as the grid numbers it, row by row from the top left: the quad's 0 and 1 along the top, 2 and 3 below.
            .Append($" ItemVertex {system.Name}(ItemVertex v) {{ {space}::item.v = v; {space}::xanaduSet();")
            .Append($" return {space}::{corner}(uint(v.uv.x * {cells.Columns} + 0.5) + {cells.Columns + 1} * uint(v.uv.y * {cells.Rows} + 0.5)); }}")
            .Append($" {(toFrame ? "float4" : space + "::XanaduOut")} {system.Name}_look(ItemInput i) {{ {space}::xanaduSet(); return {space}::xanaduFragment(i); }}");
        var pass = new BuildPass(system.Name, 1, null, null, [], start, start)
        {
            Draw = (cells.Columns, cells.Rows, system.Name + "_look", [.. outputs]),
            Copies = BuildPasses.ParseAt(copies, start),
            CopiesName = System.Text.RegularExpressions.Regex.IsMatch(copies, @"^\w+$") ? copies : null,
            Translucent = blend is not null,
            Blend = blend,
            Opaque = opaque,
            OrderDepth = ordered,
        };
        return (text.ToString(), pass);
    }

    /// <summary>The domain as the namespace's statics, the statements setting them from <c>copy</c>, and the copy count.</summary>
    private static (string Statics, string Set, string Copies) Domain(XsFile file, SystemItem system, IReadOnlyList<ListItem> lists)
    {
        switch (system.Domain)
        {
            case OnceDomain:
                return ("", "", "1");
            case IndexDomain { Most: null } counted:
                return ($"static uint {counted.Index};", $"{counted.Index} = copy;", counted.Count);
            case RowDomain rows:
                ListItem list = lists.FirstOrDefault(declared => declared.Name == rows.List)
                    ?? throw new XsError(file.Label, system.Line, $"{system.Name} draws the rows of {rows.List}, which isn't a list");
                if (list.Size is null)
                    throw new XsError(file.Label, system.Line, $"{rows.List} is sized by the host, so {system.Name} can't draw its rows: count them with each i < n");
                if (rows.Columns.FirstOrDefault(column => column.Access != Access.In) is { } written)
                    throw new XsError(file.Label, system.Line, $"a draw reads its rows: write in {written.Type} {written.Name}, and change the rows in a system before it");
                var statics = new StringBuilder($"static uint {rows.Row};");
                var set = new StringBuilder($"{rows.Row} = copy;");
                foreach (Column column in rows.Columns)
                {
                    if (column.Type != list.Type)
                        throw new XsError(file.Label, system.Line, $"{rows.List}'s rows are {list.Type}, not {column.Type}");
                    statics.Append($" static {column.Type} {column.Name};");
                    set.Append($" {column.Name} = {rows.List}[copy];");
                }

                return (statics.ToString(), set.ToString(), list.Size!);
            case EntityDomain { Query: { } query } entities:
                if (entities.Columns.FirstOrDefault(column => column.Access != Access.In) is { } changed)
                    throw new XsError(file.Label, system.Line, $"a draw reads its entities: write in {changed.Type} {changed.Name}, and change them in a system before it");
                if (entities.With.Count > 0 || entities.Without.Count > 0)
                    throw new XsError(file.Label, system.Line, $"a draw takes what {query} lists; filter in the query, not the draw");
                var held = new StringBuilder($"static Entity {entities.Entity};");
                var read = new StringBuilder($"{entities.Entity} = {query}[copy];");
                foreach (Column column in entities.Columns)
                {
                    held.Append($" static {column.Type} {column.Name};");
                    read.Append($" {column.Name} = world.get<{column.Type}>({entities.Entity});");
                }

                return (held.ToString(), read.ToString(), query);
            default:
                throw new XsError(file.Label, system.Line, $"{system.Name} draws over numbers (each i < n), a list's rows (each row k (in T r) in list) or a query's entities (each entity e (in T t) in query); others aren't built yet");
        }
    }

    /// <summary>The span inside a fragment block's braces; its closing brace is at <see cref="Span.End"/>.</summary>
    private static Span Inside(XsFile file, Statement fragment)
    {
        int k = file.Tokens.Select((token, at) => (token, at)).First(entry => entry.token.Start >= fragment.At.End && entry.token.Is("{")).at;
        int open = k, depth = 0;
        for (; k < file.Tokens.Count; k++)
        {
            depth += file.Tokens[k].Is("{") ? 1 : file.Tokens[k].Is("}") ? -1 : 0;
            if (depth == 0)
                break;
        }

        return new Span(file.Tokens[open].End, file.Tokens[k].Start);
    }

    /// <summary><c>each fragment T f</c> as the header of a function <paramref name="name"/> taking <c>T f</c>, by its place in the body.</summary>
    public static (Span, string) Fragment(XsFile file, SystemItem system, Statement statement, string name, string prelude = "", string returns = "float4")
    {
        int brace = file.Tokens.Select((token, k) => (token, k)).First(entry => entry.token.Start >= statement.At.End && entry.token.Is("{")).k;
        XSlang.Token last = file.Tokens[brace - 1];
        string row = file.Text[statement.At.End..last.End].Trim();
        if (prelude.Length == 0)
            return (new Span(statement.At.Start - system.Body.Start, last.End - system.Body.Start), $"{returns} {name}({row})");
        // The prelude goes inside the brace, which may sit on the next line: the lines between stay.
        XSlang.Token open = file.Tokens[brace];
        string between = Emit.Blank(file.Text[last.End..open.Start]);
        return (new Span(statement.At.Start - system.Body.Start, open.End - system.Body.Start), $"{returns} {name}({row}){between}{{{prelude}");
    }

    /// <summary><c>merge value into target [with blend mode];</c>: its target (<c>frame</c> or an image), value and blend.</summary>
    public static BlendMode? Merge(XsFile file, Statement statement, XSlang.Token[] words, out string target, out string value, out bool opaque)
    {
        opaque = false;
        int into = -1, depth = 0;
        for (int k = 1; k < words.Length && into < 0; k++)
        {
            depth += words[k].Is("(") || words[k].Is("[") ? 1 : words[k].Is(")") || words[k].Is("]") ? -1 : 0;
            if (depth == 0 && words[k].Is("into"))
                into = k;
        }

        if (into < 2 || into + 1 >= words.Length)
            throw new XsError(file.Label, statement.Line, "merge colour into frame; (with blend add, or another blend, before the ;)");
        target = words[into + 1].Text;
        value = file.Text[words[1].Start..words[into - 1].End];
        if (words.Length > into + 3 && words[into + 2].Is("with") && words[into + 3].Is("blend") && words.Length > into + 4)
        {
            string mode = words[into + 4].Text;
            return System.Enum.TryParse(mode, ignoreCase: true, out BlendMode blend) && System.Enum.IsDefined(blend)
                ? blend
                : throw new XsError(file.Label, statement.Line, $"blend is one of mix, add, sub, mul or premultiplied, not {mode}");
        }

        if (words[into + 2].Is("opaque") && words.Length > into + 3 && words[into + 3].Is(";"))
        {
            // Writes the depth, overwrites its target, never discards: what covers it is skipped early.
            opaque = target == "frame" ? true : throw new XsError(file.Label, statement.Line, "an opaque merge is into frame");
            return null;
        }

        return words[into + 2].Is(";") ? null : throw new XsError(file.Label, statement.Line, $"after merge … into {target} comes ;, opaque; or with blend mode;");
    }
}
