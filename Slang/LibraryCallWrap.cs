using System;
using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// Formats calls and module imports for library-shipped passes (<c>[Pass]</c>, <c>[Pixels]</c>, <c>[Draw]</c>,
/// <c>[MeshDraw]</c>), forwarding lent buffers, blocks, images and scalar arguments in declaration order.
/// </summary>
internal static class LibraryCallWrap
{
    /// <summary>Qualified function call target: <c>lib.fn</c> for a library pass, <c>effect0::fn</c> for a stack pass.</summary>
    public static string Target(BuildPass pass, string fn) =>
        pass.Library is { } lib ? $"{lib.Name}.{fn}" : $"effect0::{fn}";

    /// <summary>Distinct <c>import module;</c> lines for all library passes in <paramref name="passes"/>.</summary>
    public static string Imports(IEnumerable<BuildPass> passes) =>
        string.Join("\n", passes
            .Select(p => p.Library?.Module)
            .Where(m => m is not null)
            .Distinct(StringComparer.Ordinal)
            .Select(m => $"import {m};"));

    /// <summary>
    /// Formatted argument list for <paramref name="pass"/>'s parameters (buffers, blocks, images, and scalars from
    /// <paramref name="scalarBlock"/>). Returns empty string when there are no parameters.
    /// </summary>
    public static string Args(StackBuild build, BuildPass pass, string? scalarBlock, bool leadingComma = true)
    {
        if (pass.Parameters.Length == 0)
            return "";
        int number = 0, lent = 0, block = 0, img = 0;
        var items = new List<string>(pass.Parameters.Length);
        foreach (BuildParameter parameter in pass.Parameters)
        {
            items.Add(parameter switch
            {
                { IsBuffer: true } => $"effect0::{build.Buffers[pass.Bound[lent++]].Name}",
                { Block: not null } => $"effect0::{pass.Blocks[block++].Name}",
                { IsImage: true } => $"effect0::{build.Images[pass.BoundImages[img++]].Name}",
                { Scalar: "float" } when scalarBlock is not null => $"asfloat({scalarBlock}.args[{number / 4}][{number++ % 4}])",
                { Scalar: "int" } when scalarBlock is not null => $"int({scalarBlock}.args[{number / 4}][{number++ % 4}])",
                _ when scalarBlock is not null => $"{scalarBlock}.args[{number / 4}][{number++ % 4}]",
                _ => throw new InvalidOperationException($"{pass.Name}: scalar parameter '{parameter.Name}' is not supported on this pass kind."),
            });
        }

        string joined = string.Join(", ", items);
        return leadingComma ? ", " + joined : joined;
    }

    /// <summary>Fragment shader argument list for a library draw: <c>i</c> plus all lent parameters.</summary>
    public static string ShadeArgs(StackBuild build, BuildPass pass) =>
        "i" + Args(build, pass, "xanaduDrawBox");

    /// <summary>Evaluates sizes for a library pass (blocks' sizes by <c>param.size</c> and bare <c>size</c>, scalars, and module constants).</summary>
    public static Func<string, BuildValue?> SizesLookup(BuildPass pass, BuildValue[]? scalarValues = null)
    {
        var given = new Dictionary<string, BuildValue>();
        BuildParameter[] blocks = [.. pass.Parameters.Where(parameter => parameter.Block is not null)];
        for (int b = blocks.Length - 1; b >= 0; b--)
            foreach ((string size, BuildValue value) in pass.Blocks[b].Sizes)
                given[$"{blocks[b].Name}.{size}"] = given[size] = value;
        if (scalarValues is not null)
            for (int k = 0; k < pass.Arguments.Length && k < scalarValues.Length; k++)
                given[pass.Arguments[k]] = scalarValues[k];
        StackLibrary library = pass.Library!;
        return name => given.TryGetValue(name, out BuildValue value) ? value : library.Constant(name);
    }
}
