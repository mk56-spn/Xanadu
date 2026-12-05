using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xanadu.Core.Rendering;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// A mesh draw (grammar.md §4, batch E; built as proposed, open to change):
/// <c>system name [launch grid(w, h) cell c [count f(c)]] each meshlet m (n corners, t triangles | Shape) { …; raster m
/// each fragment ItemInput f { merge … into frame; } }</c>. The statements before <c>raster m</c> are each thread's work
/// on its corner and triangle (<c>MeshPart m</c>); <c>raster m</c> hands the meshlet to the rasterizer. Lowered to the
/// mesh function the draw's mesh stage calls, every line where it was, the fragment block a function after it, and
/// for <c>count</c> the task function. A shape type gives the counts (its <c>CORNERS</c> and <c>TRIANGLES</c>).
/// </summary>
internal static class XsMeshDraws
{
    /// <summary>The draw's text in place of the system, and its pass.</summary>
    public static (string Text, BuildPass Pass) Lower(XsFile file, SystemItem system, MeshletDomain meshlet, BuildConstants constants, int start)
    {
        string label = file.Label, name = system.Name;
        (long corners, long triangles) = Sizes(file, system, meshlet, constants, start);
        Statement[] rasters = [.. system.Statements.Where(statement => statement.Kind == StatementKind.Raster)];
        if (rasters is not [var raster])
            throw new XsError(label, system.Line, $"{name} hands its meshlet to the rasterizer once: raster {meshlet.Part}");
        string[] rastered = raster.At.Of(file.Text).Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        bool ordered = rastered is [_, _, "ordered"];
        if (rastered.Length != (ordered ? 3 : 2) || rastered[0] != "raster" || rastered[1] != meshlet.Part)
            throw new XsError(label, raster.Line, $"a meshlet is rastered whole: raster {meshlet.Part} (ordered, to keep each corner's depth as its z)");

        Launch? launch = system.Launch;
        // The cell, as the mesh stage has it, in the task and the fragment too.
        string cell = launch is null ? "" : $" Cell {launch.Cell} = {Cell(launch)};";
        List<(Span, string)> swaps = [(Relative(system, raster.At), $"return {meshlet.Part}; }}")];
        BlendMode? blend = null;
        bool merged = false, opaque = false;
        foreach (Statement statement in system.Statements.Where(statement => statement != raster))
        {
            bool afterRaster = statement.At.Start > raster.At.Start;
            switch (statement.Kind)
            {
                case StatementKind.Fragment when afterRaster:
                    swaps.Add(XsDraws.Fragment(file, system, statement, name + "_look", cell));
                    break;
                case StatementKind.Merge when afterRaster:
                    if (merged)
                        throw new XsError(label, statement.Line, "one merge a fragment is built yet");
                    merged = true;
                    XSlang.Token[] words = [.. file.Tokens.Where(token => token.Start >= statement.At.Start && token.End <= statement.At.End)];
                    blend = XsDraws.Merge(file, statement, words, out string target, out string value, out bool solid);
                    opaque |= solid;
                    if (target != "frame")
                        throw new XsError(label, statement.Line, $"a meshlet merges into frame; into {target} isn't built yet");
                    string returned = $"return ({value});";
                    swaps.Add((Relative(system, statement.At), returned + Emit.Blank(statement.At.Of(file.Text))));
                    break;
                default:
                    throw new XsError(label, statement.Line, afterRaster
                        ? $"after raster {meshlet.Part} comes the fragment block: each fragment ItemInput f {{ merge … into frame; }}"
                        : $"{statement.Kind.ToString().ToLowerInvariant()} isn't built in a meshlet yet");
            }
        }

        if (!merged)
            throw new XsError(label, system.Line, $"{name} merges nothing: after raster {meshlet.Part}, each fragment ItemInput f {{ merge colour into frame; }}");

        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        var text = new StringBuilder($"MeshPart {name}(MeshPart {meshlet.Part})").Append(Emit.Blank(header))
            .Append($"{{{cell}")
            .Append(Emit.Replaced(system.Body.Of(file.Text), swaps));
        string? task = null;
        if (launch?.Count is { } count)
        {
            task = name + "_count";
            text.Append($" uint {task}() {{{cell} return ({count}); }}");
        }

        string? counts = null;
        if (meshlet.Counts is { } made)
        {
            counts = name + "_made";
            text.Append($" uint2 {counts}() {{{cell} return ({made}); }}");
        }

        string? copies = launch is null ? null : $"({launch.Width}) * ({launch.Height})";
        var pass = new BuildPass(name, 1, null, null, [], start, start)
        {
            Mesh = ((int)corners, (int)triangles, counts, task),
            Draw = (1, 1, name + "_look", [new DrawOutput(null, "float4")]),
            Copies = copies is null ? null : BuildPasses.ParseAt(copies, start),
            Translucent = blend is not null,
            Blend = blend,
            Opaque = opaque,
            OrderDepth = ordered,
        };
        return (text.ToString(), pass);
    }

    /// <summary>The cell a copy draws in: copy's place in the grid over the item's box.</summary>
    private static string Cell(Launch launch) => $"Cell(copy, uint2({launch.Width}, {launch.Height}), boxSize)";

    private static Span Relative(SystemItem system, Span at) => new(at.Start - system.Body.Start, at.End - system.Body.Start);

    /// <summary>The meshlet's corners and triangles: as written, or the shape's.</summary>
    private static (long, long) Sizes(XsFile file, SystemItem system, MeshletDomain meshlet, BuildConstants constants, int start)
    {
        try
        {
            (long corners, long triangles) = meshlet.Shape is { } shape
                ? BuildMeshEach.ShapeSizes(shape, file.Text, constants, start)
                : (Whole(meshlet.Corners!), Whole(meshlet.Triangles!));
            if (corners < 1 || triangles < 1 || corners > BuildPasses.MostMeshParts || triangles > BuildPasses.MostMeshParts)
                throw new XsError(file.Label, system.Line, $"a meshlet makes 1 to {BuildPasses.MostMeshParts} corners and triangles, not {corners} and {triangles}");
            return (corners, triangles);
        }
        catch (BuildProblem problem)
        {
            throw new XsError(file.Label, system.Line, problem.Message.TrimEnd('.'));
        }

        long Whole(string written) => BuildPasses.Evaluate(BuildPasses.ParseAt(written, start), start, constants.Of) is { Whole: true } value
            ? value.Long
            : throw new XsError(file.Label, system.Line, $"a meshlet's corners and triangles are whole numbers, not {written}");
    }
}
