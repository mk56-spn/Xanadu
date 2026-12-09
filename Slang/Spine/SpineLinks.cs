using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The components every plan has for what links an entity to another or orders it (Docs/xslang/spine.md §10.8 item 4):
/// the surface it draws into (<c>Target</c>), the one it reads (<c>Reads</c>), its material and theme (whose components
/// it falls back on), and its draw order. They were per-id tables; as components they live in archetypes like any other.
/// <c>add Target(surface) to e</c> takes the other entity (or, for <c>DrawOrder</c>, a number).
/// </summary>
public static class SpineLinks
{
    public const string Target = "Target", Reads = "Reads", Material = "MaterialRef", Theme = "ThemeRef", Order = "DrawOrder";

    /// <summary>The link components and the one field each holds.</summary>
    public static readonly IReadOnlyList<(string Name, string Field)> All =
        [(Target, "id"), (Reads, "id"), (Material, "id"), (Theme, "id"), (Order, "order")];

    /// <summary><paramref name="ir"/> with every link component it does not declare itself, after its own.</summary>
    internal static SpineIr Declare(SpineIr ir)
    {
        List<SpineComponent> components = [.. ir.Components];
        foreach ((string name, string field) in All)
            if (!components.Any(c => c.Name == name))
                components.Add(new SpineComponent(name, IsPublic: true, $"uint {field};", 0, "spine-links"));
        return ir with { Components = components };
    }

    /// <summary>The field an <c>add</c> of link <paramref name="name"/> sets; null when it is no link.</summary>
    internal static string? FieldOf(string name) => All.FirstOrDefault(l => l.Name == name).Field;
}
