using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xanadu.Core.Rendering;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// A mesh draw (grammar.md §4, batch E; built as proposed, open to change):
/// <c>system name [launch grid(w, h) cell c [count f(c)] | launch row r in rows] each meshlet m (n corners, t triangles | Shape) { …; raster m
/// each fragment ItemInput f { merge … into frame; } }</c> (or into images of the stack, as a quad draw does). The statements before <c>raster m</c> are each thread's work
/// on its corner and triangle (<c>MeshPart m</c>); <c>raster m</c> hands the meshlet to the rasterizer. Lowered to the
/// mesh function the draw's mesh stage calls, every line where it was, the fragment block a function after it, and
/// for <c>count</c> the task function. A shape type gives the counts (its <c>CORNERS</c> and <c>TRIANGLES</c>).
/// </summary>
internal static class XsMeshDraws
{
    /// <summary>The draw's text in place of the system, and its pass.</summary>
    /// <param name="targets">The images its fragment merges into; empty when it merges into the frame.</param>
    public static (string Text, BuildPass Pass) Lower(XsFile file, SystemItem system, MeshletDomain meshlet, IReadOnlyList<ImageItem> images,
        BuildConstants constants, int start, out string[] targets)
    {
        string label = file.Label, name = system.Name;
        (long corners, long triangles) = Sizes(file, system, meshlet, constants, start);
        Statement[] rasters = [.. system.Statements.Where(statement => statement.Kind == StatementKind.Raster)];
        if (rasters is not [var raster])
            throw new XsError(label, system.Line, $"{name} hands its meshlet to the rasterizer once: raster {meshlet.Part}");
        string[] rastered = raster.At.Of(file.Text).Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        bool ordered = system.OrderDepth;
        if (rastered.Length != 2 || rastered[0] != "raster" || rastered[1] != meshlet.Part)
            throw new XsError(label, raster.Line, $"a meshlet is rastered whole: raster {meshlet.Part} ([OrderDepth] on the system keeps each corner's depth as its z)");

        Launcher? launch = system.Launch;
        // The cell or row, as the mesh stage has it, in the task and the fragment too.
        string cell = launch switch
        {
            Launch { Cell: { } cellName } grid => $" Cell {cellName} = {Cell(grid)};",
            RowLaunch { Row: { } rowName } rows => $" let {rowName} = {rows.Rows}[copy];",
            _ => "",
        };
        List<(Span, string)> swaps = [(Relative(system, raster.At), $"return {meshlet.Part}; }}")];
        var merges = new XsMerges(file, system);
        Statement? fragment = null;
        foreach (Statement statement in system.Statements.Where(statement => statement != raster))
        {
            bool afterRaster = statement.At.Start > raster.At.Start;
            switch (statement.Kind)
            {
                case StatementKind.Fragment when afterRaster:
                    fragment = fragment is null ? statement : throw new XsError(label, statement.Line, $"{name} has one each fragment block");
                    break;
                case StatementKind.Merge when afterRaster:
                    merges.Add(statement);
                    break;
                default:
                    throw new XsError(label, statement.Line, afterRaster
                        ? $"after raster {meshlet.Part} comes the fragment block: each fragment ItemInput f {{ merge … into frame; }}"
                        : $"{statement.Kind.ToString().ToLowerInvariant()} isn't built in a meshlet yet");
            }
        }

        (DrawOutput[] outputs, string outStruct) = merges.Lower(fragment, images, name + "_look", cell, name + "_out", swaps);
        targets = merges.Targets;
        BlendMode? blend = merges.Blend;

        string header = file.Text[system.At.Start..(system.Body.Start - 1)];
        var text = new StringBuilder($"{outStruct}MeshPart {name}(MeshPart {meshlet.Part})").Append(Emit.Blank(header))
            .Append($"{{{cell}")
            .Append(Emit.Replaced(system.Body.Of(file.Text), swaps));
        string? task = null;
        if ((launch as Launch)?.Count is { } count)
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

        string? copies = launch switch
        {
            Launch grid => $"({grid.Width}) * ({grid.Height})",
            RowLaunch rows => rows.Rows,
            _ => null,
        };
        var pass = new BuildPass(name, 1, null, null, [], start, start)
        {
            Mesh = ((int)corners, (int)triangles, counts, task),
            Draw = (1, 1, name + "_look", outputs),
            Copies = copies is null ? null : BuildPasses.ParseAt(copies, start),
            CopiesName = launch is RowLaunch named ? named.Rows : null,
            Translucent = blend is not null,
            Blend = blend,
            Opaque = system.Opaque,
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
                ? MeshShapes.Sizes(shape, file.Text, constants, start)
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
