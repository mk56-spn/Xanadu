using System.Globalization;
using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// Geometry (§5.1): a function that shapes the entities looks draw. It isn't listed; it runs after the frame, for each
/// entity a look draws that has its components and tags.
/// - <c>[Meshlet(corners, triangles, meshlets)]</c> over a <c>Meshlet</c>: its body stands in the mesh shader, since it writes the shader's outputs.
/// - <c>[Corners(n)]</c> over a <c>Corner</c>: a function of its own, which the vertex shader calls and which places the corner.
/// - <c>[Grid(across, down)]</c> over a <c>GridPoint</c>: a function that returns the point, which a mesh shader calls for every point of a tile (<see cref="FrameGrids"/>).
/// </summary>
internal static class FrameGeometry
{
    private const string Forms = "'[Meshlet(corners, triangles)]' and a 'Meshlet m', '[Corners(n)]' and a 'Corner c', or '[Grid(across, down)]' and a 'GridPoint p'";

    public static void Check(FrameProgram program, FrameFunction geometry)
    {
        if (geometry.Role != FunctionRole.Geometry)
            return;
        SystemShape shape = geometry.Shape!;
        void Problem(int line, string message) => program.Problem(geometry.Module, line, $"{geometry.Name}: {message}");
        foreach (ParamUse use in shape.Params.Where(p => p.Role == ParamRole.Write))
            Problem(use.Param.Line, $"geometry only draws: take 'in {use.Param.Type}', not '{use.Param.Mode.ToString().ToLowerInvariant()}'");
        foreach (ParamUse use in shape.Params.Where(p => p.Role == ParamRole.Without))
            Problem(use.Param.Line, $"geometry draws every entity that has its components and tags: it can't filter out {use.Param.Type}");

        int line = geometry.Item.Line;
        if (shape.Params.Count(p => p.Role is ParamRole.Meshlet or ParamRole.Corner or ParamRole.Point) != 1
            || geometry.Item.AttributeList.Count(a => a.Name is "Meshlet" or "Corners" or "Grid") != 1
            || geometry.Setting(Setting(shape.Runs)) is not { } setting)
        {
            Problem(line, $"geometry takes {Forms}");
            return;
        }

        IReadOnlyList<string> given = Given(geometry);
        switch (shape.Runs)
        {
            case Runs.Meshlets when given.Count is not (2 or 3) || !Within(given[0], 3) || !Within(given[1], 1):
                Problem(setting.Line, "[Meshlet(corners, triangles, meshlets)] takes the most corners (3 to 256) and triangles (1 to 256) a meshlet has, as numbers, and how many meshlets an entity takes (1 when left out)");
                break;
            case Runs.Meshlets when given.Count == 3 && shape.Params.FirstOrDefault(p => p.Role == ParamRole.MadeFrom && p.Param.Name is { } name && Names(given[2], name)) is { } prefab:
                Problem(setting.Line, $"how many meshlets an entity takes is worked out from its components: take the one {prefab.Param.Name} is read for as a parameter of its own");
                break;
            case Runs.Corners when given.Count != 1 || given[0].Length == 0:
                Problem(setting.Line, "[Corners(n)] takes how many corners a primitive has");
                break;
            case Runs.Corners when shape.Params.Count(p => p.Role == ParamRole.Row) > 1:
                Problem(line, "a corner is one of a primitive's: take one struct at most, the row of the entity's DynamicMesh it is in");
                break;
            case Runs.Points when given.Count != 2:
                Problem(setting.Line, "[Grid(across, down)] takes how many cells the grid has each way");
                break;
            case Runs.Points when program.Modules.All(m => m.Name != FrameGrids.Library):
                Problem(setting.Line, $"[Grid] is cut into meshlets by {FrameGrids.Library}: add 'using {FrameGrids.Library};'");
                break;
        }
    }

    private static string Setting(Runs runs) => runs switch { Runs.Meshlets => "Meshlet", Runs.Corners => "Corners", _ => "Grid" };

    /// <summary>What its setting's parentheses hold.</summary>
    private static IReadOnlyList<string> Given(FrameFunction geometry) => FrameShapes.Settings(geometry.Setting(Setting(geometry.Shape!.Runs))!.Value ?? "");

    private static bool Within(string text, int least) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= least && n <= 256;

    private static bool Names(string text, string name) => Lexer.Read(text, "setting", []).Any(t => t.IsWord && t.Text == name);

    /// <summary>What it is lowered to: its own function's text, none for a meshlet's; and its system's domain and body.</summary>
    public static (string? Function, Domain Domain, string Body) Lower(FrameProgram program, FrameFunction geometry, IReadOnlyDictionary<string, PackageNameRef> names)
    {
        SystemShape shape = geometry.Shape!;
        string NameOf(ParamRole role) => shape.Params.First(p => p.Role == role).Param.Name!;
        string Count(string written) => FrameConditionText.Count(program, geometry, written);
        string entity = FrameCallText.EntityName(geometry);
        IReadOnlyList<string> given = Given(geometry);
        IReadOnlyList<Column> reads = FrameLooks.Columns(program, geometry), columns = [.. reads, .. Filters(shape, reads)];
        IReadOnlyList<string> tags = [.. shape.Params.Where(p => p.Role is ParamRole.With or ParamRole.MadeFrom && p.Type!.Kind != TypeKind.Component).Select(p => p.Type!.Name)];
        string Takes(Func<Column, string> column) => string.Concat(reads.Select(c => $", {column(c)}"));
        string name = $"_spineShape_{geometry.Name}";
        FunctionItem item = geometry.Item;
        string body = new CallBodyRewrite(program, geometry, null, (_, _, _, _) => { })
            .Text(item.BodyTokens.Start.Value, item.BodyTokens.End.Value, item.Body.Start, item.Body.End);
        switch (shape.Runs)
        {
            case Runs.Meshlets:
                return (null, new MeshletDomain(NameOf(ParamRole.Meshlet), given[0], given[1], null, Entity: entity, Columns: columns,
                    Parts: given.Count == 3 ? Count(given[2]) : null, With: tags), body);
            case Runs.Corners:
            {
                // A component with an array in it is given where it is, as a look's is.
                HashSet<string> inPlace = [.. FrameLooks.InPlace(program, geometry)];
                // Without a row the primitives are only counted: the mesh holds none, and the corner's own number says which it is in.
                ParamUse? row = shape.Params.FirstOrDefault(p => p.Role == ParamRole.Row);
                string corner = NameOf(ParamRole.Corner);
                string takes = Takes(c => $"{c.Type}{(inPlace.Contains(c.Name) ? "*" : "")} {c.Name}");
                string gives = Takes(c => inPlace.Contains(c.Name) ? $"_spineAt_{c.Type}({entity}.id)" : c.Name);
                return ($"void {name}(Entity {entity}, inout SpineCorner {corner}{(row is null ? "" : $", {row.Type!.Name} {row.Param.Name}")}{takes}) {{{body}}}",
                    new CornerDomain(corner, Count(given[0]), row?.Type!.Name, row?.Param.Name, entity, columns, tags),
                    $"{name}({entity}, {corner}{(row is null ? "" : $", {row.Param.Name}")}{gives});");
            }

            default:
                return ($"float3 {name}(Entity {entity}, SpineGridAt {NameOf(ParamRole.Point)}{Takes(c => $"{c.Type} {c.Name}")}) {{{body}}}",
                    FrameGrids.Domain(names, entity, columns, tags, Count(given[0]), Count(given[1])),
                    FrameGrids.Body(names, geometry.Name, uv => $"{name}({entity}, SpineGridAt({uv}){Takes(c => c.Name)})", Count(given[0]), Count(given[1])));
        }
    }

    /// <summary>The bare components it filters by, as columns nothing reads: the back end's own <c>with</c> is for tags.</summary>
    private static IEnumerable<Column> Filters(SystemShape shape, IReadOnlyList<Column> reads) => shape.Params
        .Where(p => p.Role == ParamRole.With && p.Type!.Kind == TypeKind.Component && reads.All(c => c.Type != p.Type.Name))
        .Select(p => new Column(Access.In, p.Type!.Name, $"_has{p.Type.Name}"));
}
