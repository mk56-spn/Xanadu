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
    public static (string Text, BuildPass Pass) Lower(XsFile file, SystemItem system, IReadOnlyList<ListItem> lists, int start)
    {
        string label = file.Label;
        string space = $"xanadu_{system.Name}";
        (string statics, string set, string copies) = Domain(file, system, lists);

        List<(Span, string)> swaps = [];
        string? corner = null;
        BlendMode? blend = null;
        bool merged = false;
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
                    swaps.Add(Fragment(file, system, statement, "xanaduFragment"));
                    break;
                case StatementKind.Merge:
                    if (merged)
                        throw new XsError(label, statement.Line, "one merge a fragment is built yet");
                    merged = true;
                    blend = Merge(file, statement, words, out string returned);
                    swaps.Add((at, returned + Emit.Blank(statement.At.Of(file.Text))));
                    break;
                default:
                    throw new XsError(label, statement.Line, $"a draw's body holds raster, each fragment and merge; {statement.Kind.ToString().ToLowerInvariant()} isn't built in one yet");
            }
        }

        if (!merged)
            throw new XsError(label, system.Line, $"{system.Name} merges nothing: its each fragment block says merge colour into frame;");

        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        string item = "struct XanaduItem { ItemVertex v; ItemVertex corner(uint k) { return v; } }; static XanaduItem item;";
        var text = new StringBuilder($"namespace {space}").Append(Emit.Blank(header)).Append($"{{ {item} {statics}")
            .Append(Emit.Replaced(system.Body.Of(file.Text), swaps))
            .Append($"void xanaduSet() {{ {set} }} }}")
            // The corner as the grid numbers it, row by row from the top left: the quad's 0 and 1 along the top, 2 and 3 below.
            .Append($" ItemVertex {system.Name}(ItemVertex v) {{ {space}::item.v = v; {space}::xanaduSet();")
            .Append($" return {space}::{corner}(uint(v.uv.x * {cells.Columns} + 0.5) + {cells.Columns + 1} * uint(v.uv.y * {cells.Rows} + 0.5)); }}")
            .Append($" float4 {system.Name}_look(ItemInput i) {{ {space}::xanaduSet(); return {space}::xanaduFragment(i); }}");
        var pass = new BuildPass(system.Name, 1, null, null, [], start, start)
        {
            Draw = (cells.Columns, cells.Rows, system.Name + "_look", [new DrawOutput(null, "float4")]),
            Copies = BuildPasses.ParseAt(copies, start),
            CopiesName = System.Text.RegularExpressions.Regex.IsMatch(copies, @"^\w+$") ? copies : null,
            Translucent = blend is not null,
            Blend = blend,
        };
        return (text.ToString(), pass);
    }

    /// <summary>The domain as the namespace's statics, the statements setting them from <c>copy</c>, and the copy count.</summary>
    private static (string Statics, string Set, string Copies) Domain(XsFile file, SystemItem system, IReadOnlyList<ListItem> lists)
    {
        switch (system.Domain)
        {
            case IndexDomain { Most: null } counted:
                return ($"static uint {counted.Index};", $"{counted.Index} = copy;", counted.Count);
            case RowDomain rows:
                ListItem list = lists.FirstOrDefault(declared => declared.Name == rows.List)
                    ?? throw new XsError(file.Label, system.Line, $"{system.Name} draws the rows of {rows.List}, which isn't a list");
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

                return (statics.ToString(), set.ToString(), list.Size);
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

    /// <summary><c>each fragment T f</c> as the header of a function <paramref name="name"/> taking <c>T f</c>, by its place in the body.</summary>
    public static (Span, string) Fragment(XsFile file, SystemItem system, Statement statement, string name, string prelude = "")
    {
        int brace = file.Tokens.Select((token, k) => (token, k)).First(entry => entry.token.Start >= statement.At.End && entry.token.Is("{")).k;
        XSlang.Token last = file.Tokens[brace - 1];
        string row = file.Text[statement.At.End..last.End].Trim();
        if (prelude.Length == 0)
            return (new Span(statement.At.Start - system.Body.Start, last.End - system.Body.Start), $"float4 {name}({row})");
        // The prelude goes inside the brace, which may sit on the next line: the lines between stay.
        XSlang.Token open = file.Tokens[brace];
        string between = Emit.Blank(file.Text[last.End..open.Start]);
        return (new Span(statement.At.Start - system.Body.Start, open.End - system.Body.Start), $"float4 {name}({row}){between}{{{prelude}");
    }

    /// <summary><c>merge colour into frame [with blend mode];</c> as <c>return (colour);</c>, and its blend.</summary>
    public static BlendMode? Merge(XsFile file, Statement statement, XSlang.Token[] words, out string returned)
    {
        int into = -1, depth = 0;
        for (int k = 1; k < words.Length && into < 0; k++)
        {
            depth += words[k].Is("(") || words[k].Is("[") ? 1 : words[k].Is(")") || words[k].Is("]") ? -1 : 0;
            if (depth == 0 && words[k].Is("into"))
                into = k;
        }

        if (into < 2 || into + 1 >= words.Length)
            throw new XsError(file.Label, statement.Line, "merge colour into frame; (with blend add, or another blend, before the ;)");
        if (words[into + 1].Text != "frame")
            throw new XsError(file.Label, statement.Line, $"merge into frame is the one merge built yet, not into {words[into + 1].Text}");
        returned = $"return ({file.Text[words[1].Start..words[into - 1].End]});";
        if (words.Length > into + 3 && words[into + 2].Is("with") && words[into + 3].Is("blend") && words.Length > into + 4)
        {
            string mode = words[into + 4].Text;
            return System.Enum.TryParse(mode, ignoreCase: true, out BlendMode blend) && System.Enum.IsDefined(blend)
                ? blend
                : throw new XsError(file.Label, statement.Line, $"blend is one of mix, add, sub, mul or premultiplied, not {mode}");
        }

        return words[into + 2].Is(";") ? null : throw new XsError(file.Label, statement.Line, "after merge … into frame comes ; or with blend mode;");
    }
}
