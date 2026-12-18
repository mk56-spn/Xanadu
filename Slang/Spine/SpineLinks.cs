using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The components every plan has for what links an entity to another or orders it: the surface it draws into
/// (<c>Target</c>), the one it reads (<c>Reads</c>), its material and theme (whose components it falls back on), and its
/// draw order. The first four are link components (<c>link component Target { Entity target; }</c>, their target's id
/// what incoming links are indexed by); <c>DrawOrder</c> is a plain <c>uint</c> component. They were per-id tables; as
/// components they live in archetypes like any other. <c>add Target(surface) to e</c> takes the entity (or, for
/// <c>DrawOrder</c>, a number).
/// </summary>
public static class SpineLinks
{
    public const string Target = "Target", Reads = "Reads", Material = "MaterialRef", Theme = "ThemeRef", Order = "DrawOrder";

    /// <summary>One of the link/order components: its name, its one field, the field's type, and whether it links an entity.</summary>
    public sealed record LinkInfo(string Name, string Field, string Type, bool IsLink);

    /// <summary>The link and order components and the one field each holds.</summary>
    public static readonly IReadOnlyList<LinkInfo> All =
    [
        new(Target, "target", "Entity", true),
        new(Reads, "target", "Entity", true),
        new(Material, "target", "Entity", true),
        new(Theme, "target", "Entity", true),
        new(Order, "order", "uint", false),
    ];

    /// <summary><paramref name="ir"/> with every link component it does not declare itself, after its own.</summary>
    internal static SpineIr Declare(SpineIr ir)
    {
        List<SpineComponent> components = [.. ir.Components];
        foreach (LinkInfo link in All)
            if (!components.Any(c => c.Name == link.Name))
                components.Add(new SpineComponent(link.Name, true, $"{link.Type} {link.Field};", 0, "spine-links", null,
                    link.IsLink ? ComponentIndexKind.Link : ComponentIndexKind.None, link.IsLink ? link.Field : null, link.IsLink ? link.Type : null));
        return ir with { Components = components };
    }

    /// <summary>The field a link/order component named <paramref name="name"/> holds; null when it is no such component.</summary>
    internal static string? FieldOf(string name) => All.FirstOrDefault(link => link.Name == name)?.Field;
}
