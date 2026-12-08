using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// A library block a stack declares (<see cref="BuildBlocks"/>): its lists under one name.
/// <code>
/// [Size(CAP)] Gathered&lt;uint&gt; alive;   // a list threads add to, and its count
/// [Cached] [Size(PAGES)] Meshes pool;   // a mesh pool, its corners, triangles, pages and the pages taken
/// </code>
/// Its lists are named by their path (<c>alive_items</c>, <c>sparks_places_given</c>). The rewrite declares them and a
/// property by the declared name that hands them to the type, so code only ever names the whole.
/// </summary>
/// <param name="Type">The library type, as the property returns it: <c>Gathered&lt;uint&gt;</c>, <c>Meshes</c>.</param>
/// <param name="Made">The type's constructor arguments: its sizes, its lists by name, the blocks it holds made.</param>
/// <param name="CountIn">The list whose first uint is its count, for a draw's <c>copies:</c>: its <c>[Copies]</c> part's,
/// followed down through the blocks it holds; null when it has none to draw by.</param>
public sealed record BuildBundle(string Name, string Type, int Start, int End, string Made, string? CountIn)
{
    /// <summary>The library block it declares.</summary>
    public required BlockType Block { get; init; }

    /// <summary>A block's sizes by name, as its declaration gave them: what its passes' <c>over:</c> reads.</summary>
    public IReadOnlyDictionary<string, BuildValue> Sizes { get; init; } = new Dictionary<string, BuildValue>();

    /// <summary>The images this block owns, by part name (<c>colour</c> → index in <see cref="StackBuild.Images"/>).</summary>
    public IReadOnlyDictionary<string, int> Images { get; init; } = new Dictionary<string, int>();

    /// <summary>Its lists (and owned images, if any) declared at their bindings, then the property by its name: one line, as the declaration was.</summary>
    public string Rewritten(IReadOnlyList<BuildBuffer> buffers, System.Func<int, string> declared, string ownedImages = "") =>
        string.Join(" ", Enumerable.Range(0, buffers.Count).Where(k => buffers[k].Bundle == Name).Select(declared))
        + (ownedImages.Length > 0 ? " " + ownedImages : "")
        + $" property {Type} {Name} {{ get {{ return {Type}({Made}); }} }}";
}
