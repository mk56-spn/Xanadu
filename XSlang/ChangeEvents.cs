namespace XSlang;

/// <summary>The built-in structural-change event streams the world raises on command playback.</summary>
public enum ChangeEventKind
{
    /// <summary>An entity became alive: a spawn, or a CPU mirror's first component materialised it.</summary>
    Spawned,
    /// <summary>An alive entity was despawned.</summary>
    Despawned,
    /// <summary>A component was added to an entity (<c>Added&lt;T&gt;</c>).</summary>
    Added,
    /// <summary>A component was removed from an entity (<c>Removed&lt;T&gt;</c>); the row carries the old value.</summary>
    Removed,
    /// <summary>A tag was added to an entity (<c>TagAdded&lt;T&gt;</c>).</summary>
    TagAdded,
    /// <summary>A tag was removed from an entity (<c>TagRemoved&lt;T&gt;</c>).</summary>
    TagRemoved,
    /// <summary>A relation under a key was added to an entity (<c>RelationAdded&lt;R&gt;</c>).</summary>
    RelationAdded,
    /// <summary>A relation under a key was removed from an entity (<c>RelationRemoved&lt;R&gt;</c>); the row carries the old value.</summary>
    RelationRemoved,
}

/// <summary>The names of the built-in change events and what each watches.</summary>
public static class ChangeEvents
{
    /// <summary>The built-in event a word names, or null for a declared event's name.</summary>
    public static ChangeEventKind? KindOf(string name) => name switch
    {
        "Spawned" => ChangeEventKind.Spawned,
        "Despawned" => ChangeEventKind.Despawned,
        "Added" => ChangeEventKind.Added,
        "Removed" => ChangeEventKind.Removed,
        "TagAdded" => ChangeEventKind.TagAdded,
        "TagRemoved" => ChangeEventKind.TagRemoved,
        "RelationAdded" => ChangeEventKind.RelationAdded,
        "RelationRemoved" => ChangeEventKind.RelationRemoved,
        _ => null,
    };

    /// <summary>Whether a kind watches one component, tag or relation named in <c>&lt;…&gt;</c>.</summary>
    public static bool TakesSubject(ChangeEventKind kind) => kind is not (ChangeEventKind.Spawned or ChangeEventKind.Despawned);

    /// <summary>Whether a kind watches a relation (<c>RelationAdded</c> or <c>RelationRemoved</c>).</summary>
    public static bool IsRelation(ChangeEventKind kind) => kind is ChangeEventKind.RelationAdded or ChangeEventKind.RelationRemoved;
}
