using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Checks what the Spine lowering reads from a system's domain and header: every column, <c>with</c> and <c>without</c>
/// names a declared component or tag of the right kind, looks read columns only, and <c>after</c> names a system of
/// the plan. Nothing here is silently ignored.
/// </summary>
internal static class SpineValidation
{
    public static void Check(SpineIr ir)
    {
        HashSet<string> components = [.. ir.Components.Select(c => c.Name)];
        HashSet<string> tags = [.. ir.Tags.Select(t => t.Name), .. ir.Prefabs.Select(p => p.Name)];
        HashSet<string> systems = [.. ir.Doll1Systems.Select(s => s.Name)];
        foreach (SpineDoll1System sys in ir.Doll1Systems)
            foreach (string dep in sys.After)
                if (!systems.Contains(dep))
                    throw new XsError(sys.SourceLabel, sys.Line, $"{sys.Name} is after {dep}, which isn't a system of the plan");
        foreach (SpineDoll1System sys in ir.Doll1Systems)
            Domain(sys.Domain, sys.Name, sys.SourceLabel, sys.Line, components, tags);
        foreach (SpineGeometrySystem sys in ir.GeometrySystems)
            Domain(sys.Meshlet, sys.Name, sys.SourceLabel, sys.Line, components, tags);
        foreach (SpineCornerSystem sys in ir.CornerSystems)
            Domain(sys.Corner, sys.Name, sys.SourceLabel, sys.Line, components, tags);
        foreach (SpineFragmentSystem sys in ir.FragmentSystems)
            Domain(sys.Domain, sys.Name, sys.SourceLabel, sys.Line, components, tags);
    }

    private static void Domain(Domain domain, string name, string label, int line, IReadOnlySet<string> components, IReadOnlySet<string> tags)
    {
        switch (domain)
        {
            case EntityDomain each:
                Columns(each.Columns, name, label, line, components, tags, readableOnly: false);
                Kinds(each.With, "with", name, label, line, components, tags);
                Kinds(each.Without, "without", name, label, line, components, tags);
                break;
            case FragmentDomain look:
                Columns(look.Columns, name, label, line, components, tags, readableOnly: true);
                Kinds(look.With, "with", name, label, line, components, tags);
                Kinds(look.Without, "without", name, label, line, components, tags);
                break;
            case MeshletDomain meshlet:
                Columns(meshlet.Columns ?? [], name, label, line, components, tags, readableOnly: true);
                TagsOnly(meshlet.With ?? [], name, label, line, components, tags);
                break;
            case CornerDomain corner:
                Columns(corner.Columns, name, label, line, components, tags, readableOnly: true);
                TagsOnly(corner.With ?? [], name, label, line, components, tags);
                break;
        }
    }

    private static void Columns(IReadOnlyList<Column> columns, string name, string label, int line,
        IReadOnlySet<string> components, IReadOnlySet<string> tags, bool readableOnly)
    {
        foreach (Column column in columns)
        {
            string access = column.Access == Access.In ? "in" : column.Access == Access.Out ? "out" : "inout";
            if (!components.Contains(column.Type))
                throw new XsError(label, line, tags.Contains(column.Type)
                    ? $"{name}: column {column.Type} {column.Name} reads a component, and {column.Type} is a tag; write with {column.Type}"
                    : $"{name}: column {column.Type} {column.Name} reads {column.Type}, which isn't a declared component");
            if (readableOnly && column.Access != Access.In)
                throw new XsError(label, line, $"{name}: column {access} {column.Type} {column.Name}: a look's columns are read, `in` only");
        }
    }

    private static void Kinds(IReadOnlyList<string> names, string clause, string name, string label, int line,
        IReadOnlySet<string> components, IReadOnlySet<string> tags)
    {
        foreach (string kind in names)
            if (!components.Contains(kind) && !tags.Contains(kind))
                throw new XsError(label, line, $"{name} says {clause} {kind}, which isn't a declared component or tag");
    }

    private static void TagsOnly(IReadOnlyList<string> names, string name, string label, int line,
        IReadOnlySet<string> components, IReadOnlySet<string> tags)
    {
        foreach (string kind in names)
        {
            if (tags.Contains(kind))
                continue;
            throw new XsError(label, line, components.Contains(kind)
                ? $"{name} says with {kind}, which is a component; a meshlet system filters with tags"
                : $"{name} says with {kind}, which isn't a declared tag");
        }
    }
}
