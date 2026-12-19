using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// What each pass's compiled code reads and writes, by name (grammar.md §3, "Order comes from data"): the lists,
/// resources, blocks and images its SPIR-V touches, through the stack's functions and the library's alike. A stack is
/// compiled once in the order its headers and <c>after</c>s give, then ordered again from this (<see cref="XsOrder"/>).
/// The world's columns and the compiler's own lists (<c>xanadu…</c>) stay out: the world orders by its groups and
/// columns, the compiler's systems by their <c>after</c>.
/// </summary>
public sealed class XsAccess
{
    private readonly Dictionary<int, (string[] Reads, string[] Writes)> _passes = [];

    /// <summary>Pass <paramref name="pass"/>'s reads and writes; none for a pass it has no record of.</summary>
    public (string[] Reads, string[] Writes) Of(int pass) => _passes.GetValueOrDefault(pass, ([], []));

    /// <summary>
    /// The plan again, ordered by what <paramref name="compiled"/>'s code reads and writes, when that changes the order
    /// its headers gave; null when the order stands, or for no graph. The order never changes the lowered code
    /// (<paramref name="lowered"/>), so the compiled passes stand too.
    /// </summary>
    internal static (StackBuild Build, GraphGroup[] Groups)? Reordered(string name, string written, string lowered, CompiledBuild? compiled,
        HostList[] filled)
    {
        if (compiled is null)
            return null;
        string again = StackLowering.Lower(name, written, false, out _, out GraphGroup[] groups, out StackBuild? build, Of(compiled));
        if (build is null || build.Order.SequenceEqual(compiled.Shape.Order))
            return null;
        if (again != lowered)
            throw new System.InvalidOperationException($"{name}: ordering by what the code reads and writes changed the lowered code");
        build.Filled = filled;
        return (build, groups);
    }

    /// <summary>Read off a compiled build.</summary>
    public static XsAccess Of(CompiledBuild compiled)
    {
        StackBuild build = compiled.Shape;
        var access = new XsAccess();
        for (int p = 0; p < compiled.Passes.Length; p++)
        {
            CompiledPass pass = compiled.Passes[p];
            HashSet<string> reads = [], writes = [];
            void Buffers(int[] used, GraphAccess[] how)
            {
                for (int k = 0; k < used.Length; k++)
                    if (BufferName(build.Buffers[used[k]]) is { } name)
                        Add(name, k < how.Length ? how[k] : GraphAccess.ReadWrite);
            }

            void Images(IEnumerable<int> used, GraphAccess how)
            {
                foreach (int image in used)
                    foreach (string name in ImageNames(build, image))
                        Add(name, how);
            }

            void Add(string name, GraphAccess how)
            {
                if (how.HasFlag(GraphAccess.Read))
                    reads.Add(name);
                if (how.HasFlag(GraphAccess.Write))
                    writes.Add(name);
            }

            if (pass.Drawn is { } drawn)
            {
                Buffers(drawn.Vertex.StackBuffers, drawn.VertexAccess);
                Buffers(drawn.Fragment.StackBuffers, drawn.FragmentAccess);
                Images(drawn.Reads.Concat(drawn.Sampled), GraphAccess.Read);
            }
            else
            {
                Buffers(pass.Buffers, pass.Access);
                for (int k = 0; k < pass.Images.Length; k++)
                    Images([pass.Images[k]], k < pass.ImageAccess.Length ? pass.ImageAccess[k] : GraphAccess.ReadWrite);
                Images(pass.Sampled, GraphAccess.Read);
            }

            access._passes[p] = ([.. reads], [.. writes]);
        }

        return access;
    }

    /// <summary>
    /// What a system's launch reads on its way to the GPU's dispatch, not in its code: the declarations its count names
    /// (<c>each i &lt; births.due</c>, <c>each i in counted groups of k</c>) and the list its copies run over (<c>launch row t in tiles</c>).
    /// </summary>
    internal static IEnumerable<string> Launching(SystemItem system, IReadOnlySet<string> declared)
    {
        string[] parts = [.. system.Domain is IndexDomain counted ? new[] { counted.Count, counted.Most ?? "" } : [],
            .. system.Launch is RowLaunch rows ? new[] { rows.Rows } : []];
        return parts.SelectMany(text => System.Text.RegularExpressions.Regex.Matches(text, @"\b[A-Za-z_]\w*\b"))
            .Select(word => word.Value).Where(declared.Contains).Distinct();
    }

    /// <summary>The name a buffer is ordered by: its block's for a block's part, none for the world's and the compiler's.</summary>
    private static string? BufferName(BuildBuffer buffer) => buffer.Bundle switch
    {
        "world" => null,
        { } block => block,
        null => Checks.IsReserved(buffer.Name) ? null : buffer.Name,
    };

    /// <summary>The images a runner image is: its members when it is a pack, else itself (and its owning block, if any).</summary>
    private static IEnumerable<string> ImageNames(StackBuild build, int image) =>
        build.Packs.FirstOrDefault(pack => pack.Texture == image) is { } pack
            ? pack.Members.Select(member => member.Image.Name)
            : build.Images[image].Bundle is { } bundle
                ? [build.Images[image].Name, bundle]
                : [build.Images[image].Name];
}
