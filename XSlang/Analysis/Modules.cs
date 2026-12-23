using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>
/// Which top-level names a file sees (Docs/xslang/frame-lists.md §5.1): its own; the engine's (<c>module spine</c>); those of a
/// module it opens (<c>using a.b;</c>); what one it names (<c>using a.b as c;</c>) makes public, through that alias; what the
/// host binds by name (inboxes, outboxes, uniforms), whoever declares it; and, for a stack's files with no module of their
/// own, all of each other's.
/// </summary>
internal sealed class Modules
{
    /// <summary>The module whose names every program has.</summary>
    public const string Engine = "spine";

    private readonly Dictionary<int, string> _names = [];
    private readonly Dictionary<string, Entity> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<int, HashSet<string>> _opened = [];

    public Modules(EntityStore store)
    {
        foreach (Entity item in Analysis.Each(store.Query<Parsed>().AnyTags(Tags.Get<Kind.Module, Kind.Import>())))
        {
            if (item.GetComponent<Parsed>().Item is ModuleItem module)
            {
                _names[item.Parent.Id] = module.Name;
                _files.TryAdd(module.Name, item.Parent);
            }
            else if (item.GetComponent<Parsed>().Item is ImportItem { Alias: null } import)
            {
                if (!_opened.TryGetValue(item.Parent.Id, out HashSet<string>? opened))
                    _opened[item.Parent.Id] = opened = new(StringComparer.Ordinal);
                opened.Add(import.Module);
            }
        }
    }

    /// <summary>The file that is <paramref name="module"/>; null when it isn't one of those read.</summary>
    public Entity FileOf(string module) => _files.GetValueOrDefault(module);

    /// <summary>Whether a file says which module it is.</summary>
    public bool Named(Entity file) => _names.ContainsKey(file.Id);

    /// <summary>Whether the module is one of the files read, so what it makes public is known.</summary>
    public bool Holds(string module) => _files.ContainsKey(module);

    /// <summary>Whether <paramref name="file"/> sees <paramref name="declared"/> by its bare name.</summary>
    public bool Sees(Entity file, Entity declared)
    {
        if (declared.Parent == file)
            return true;
        if (declared.Tags.Has<Kind.Import>())
            return false;
        if (!_names.TryGetValue(declared.Parent.Id, out string? module))
            return true;
        return module == Engine || declared.Tags.HasAny(Tags.Get<Kind.Inbox, Kind.Outbox, Kind.Uniform>()) || (_opened.TryGetValue(file.Id, out HashSet<string>? opened) && opened.Contains(module));
    }

    /// <summary>The <c>using a.b as name;</c> of a file; null when it has none.</summary>
    public static Entity Alias(Entity file, string name) => Analysis.Items(file)
        .FirstOrDefault(item => item.GetComponent<Parsed>().Item is ImportItem import && import.Alias == name);

    /// <summary>What <paramref name="module"/> makes public under a name; null when it doesn't.</summary>
    public Entity Public(string module, IEnumerable<Entity> candidates) =>
        _files.TryGetValue(module, out Entity file) ? candidates.FirstOrDefault(found => found.Parent == file && !found.Tags.Has<Kind.Import>() && NeverFaded.Public(found)) : default;
}
