using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;

namespace Xanadu.Tools.Shaders;

/// <summary>The entity naming the project the IDE has open (its <see cref="Xanadu.Core.Name"/>; none while none is).</summary>
internal struct ProjectOpen : ITag;

/// <summary>On the places' entity while the IDE waits for a project to be picked (the IDE world's <c>ide.projects</c> card).</summary>
internal struct PickingProject : ITag;

/// <summary>Open the project at <see cref="Place"/> in <see cref="ShaderProjectList.Projects"/>; emitted on the places' entity.</summary>
internal readonly record struct PickProject(int Place);

/// <summary>
/// Which project the IDE has open (Docs/engine.md step 7): like a solution in Rider, picked when the tool starts, from a
/// card on the IDE's world (<c>Assets/Shaders/Spine/ide/projects.xs</c>) with the one opened last lit, or named by
/// <c>--project=</c>, or the one owning <c>--open</c>'s stack. The explorer then shows only what the project holds. A
/// pick is kept in the player's folder (<see cref="IShaderStackStore.KeepProject"/>) and, when the stack open isn't the
/// project's, opens the project's first stack. The packages are read again whenever the places are (<see cref="ShaderPlaces"/>).
/// </summary>
internal sealed class ProjectSystem
{
    /// <summary>From <c>--project=</c>: the project to open without asking.</summary>
    public static string? StartProject { get; set; }

    private readonly EntityStore _store;
    private readonly Entity _open;

    public ProjectSystem(EntityStore store, string? open)
    {
        _store = store;
        Entity places = Shelf.Places(store);
        ShaderPlaces known = places.GetComponent<ShaderPlaces>();
        string? named = StartProject;
        ShaderProject? start = named is not null ? known.Projects.FirstOrDefault(project => project.Name == named)
            : open is not null ? ShaderProjects.Owning(known.Projects, OpenPath(open), known.Packages)
            : null;
        _open = store.CreateEntity(new Name(start?.Name ?? ""), Tags.Get<ProjectOpen>());
        if (start is null)
            places.AddTag<PickingProject>();
        places.AddSignalHandler<PickProject>(signal => Pick(signal.Event.Place));
    }

    /// <summary>Asks for a project again: the card shows until one is picked.</summary>
    public static void Request(EntityStore store) => Shelf.Places(store).AddTag<PickingProject>();

    /// <summary>The project open, as the places last read know it; null while none is.</summary>
    public static ShaderProject? Open(EntityStore store)
    {
        ShaderPlaces known = Shelf.Places(store).GetComponent<ShaderPlaces>();
        string name = OpenName(store);
        return known.Projects.FirstOrDefault(project => project.Name == name);
    }

    private static string OpenName(EntityStore store)
    {
        string name = "";
        store.Query<Name>().AllTags(Tags.Get<ProjectOpen>()).EachEntity(new Named(store, n => name = n));
        return name;
    }

    /// <summary>The picker's rows, the project open (or the one opened last) lit.</summary>
    public static IdeProjectRow[] Rows(EntityStore store)
    {
        ShaderPlaces known = Shelf.Places(store).GetComponent<ShaderPlaces>();
        string? last = Open(store)?.Name ?? ShaderStacks.Store.Project();
        return [.. known.Projects.Select(project => IdeProjectRow.Of(Title(project), Note(project, known.Value, known.Packages), project.Name == last))];
    }

    private void Pick(int place)
    {
        Entity places = Shelf.Places(_store);
        ShaderPlaces known = places.GetComponent<ShaderPlaces>();
        if (place < 0 || place >= known.Projects.Count)
            return;
        ShaderProject project = known.Projects[place];
        _open.GetComponent<Name>().Value = project.Name;
        places.RemoveTag<PickingProject>();
        ShaderStacks.Store.KeepProject(project.Name);
        string? shown = Session.Stack(Session.Of(_store)) is { IsNull: false } stack ? Shelf.PathOf(stack) : null;
        if (shown is not null && project.Owns(shown, known.Packages))
            return;
        if (known.Value.FirstOrDefault(each => each.Stack && project.Owns(each.Path, known.Packages)) is { Path: { } first })
            places.EmitSignal(new OpenStack(first));
    }

    private static string OpenPath(string open) => open.StartsWith("Assets/", StringComparison.Ordinal) ? open : $"Assets/Shaders/{open}";

    private static string Title(ShaderProject project) => project.IsCanvas ? "Canvas shaders" : project.Name;

    /// <summary>A line about a project: its packages, modules and what it uses.</summary>
    private static string Note(ShaderProject project, IReadOnlyList<ShaderPlace> all, IReadOnlyList<ShaderPackage> packages)
    {
        int stacks = all.Count(place => place.Stack && project.Owns(place.Path, packages));
        if (project.IsCanvas)
            return $"{stacks} stacks outside the Spine";
        string count = project.Packages.Count == 1 ? "1 package" : $"{project.Packages.Count} packages";
        string uses = project.Dependencies.Count == 0 ? "" : "; uses " + string.Join(", ", project.Dependencies.Select(package => package.Name));
        return $"{count}, {stacks} modules{uses}";
    }

    private readonly record struct Named(EntityStore Store, Action<string> Take) : IEachEntity<Name>
    {
        public void Execute(ref Name name, int id) => Take(name.Value);
    }
}
