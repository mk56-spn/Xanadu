using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The WORLD panel's rows (<c>ide.world</c>'s <c>ideEntities</c> and <c>ideArchetypes</c>) from a listing of the game's
/// world (<see cref="SpineListings"/>): a page of its entity tree, each entity named by its id and, in short, its
/// components and tags (<c>#12 Transform, Sprite [hit]</c>), keyed by its id + 1, the one INSPECT has picked the current
/// one, one that shows only for what is under it dimmed; and its archetypes, each named by how many entities it holds and
/// the same.
/// </summary>
internal static class WorldTreeRows
{
    /// <summary>The key of the archetypes' first row, every entity (<c>ide.world</c>'s <c>IdeWorldAll</c>).</summary>
    private const uint All = 1;

    /// <summary>The rows of <paramref name="listing"/>'s page with <paramref name="picked"/> (its id + 1; 0 none) current.</summary>
    public static IdeFileRow[] Of(SpineListing listing, uint picked)
    {
        var rows = new IdeFileRow[listing.Entities.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            SpineListed e = listing.Entities[i];
            rows[i] = new IdeFileRow
            {
                Name = IdeFileRow.Name48.Of($"#{e.Id} {KindsOf(e.Prefabs, e.Components, e.Tags)}"),
                Parent = e.Parent ?? IdeFileRow.None,
                Key = e.Id + 1,
                Flags = IdeFileRow.Pickable | (e.Branch ? IdeFileRow.Branch : 0) | (e.Id + 1 == picked ? IdeFileRow.Current : 0)
                    | (e.Held ? 0 : IdeFileRow.Dimmed) | ((uint)e.Depth << IdeFileRow.DepthShift),
            };
        }
        return rows;
    }

    /// <summary>The table's rows: every entity, then each of <paramref name="archetypes"/>.</summary>
    public static IdeFileRow[] Of(List<SpineArchetypeListed> archetypes, int total)
    {
        var rows = new IdeFileRow[archetypes.Count + 1];
        rows[0] = Row(All, total, "every entity") with { Flags = IdeFileRow.Pickable | IdeFileRow.Current };
        for (int i = 0; i < archetypes.Count; i++)
            rows[i + 1] = Row(archetypes[i].Key, archetypes[i].Count, archetypes[i] is { Prefabs.Count: 0, Components.Count: 0, Tags.Count: 0 } ? "nothing" : KindsOf(archetypes[i].Prefabs, archetypes[i].Components, archetypes[i].Tags));
        return rows;

        static IdeFileRow Row(uint key, int count, string what) => new()
        {
            Name = IdeFileRow.Name48.Of(count.ToString("N0", CultureInfo.InvariantCulture) + "  " + what),
            Parent = IdeFileRow.None,
            Key = key,
            Flags = IdeFileRow.Pickable,
        };
    }

    public static bool Same(IdeFileRow[] a, IdeFileRow[] b) =>
        MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));

    /// <summary>What it was made from, then its components, then its tags: <c>Card: Node, Stack [Hidden]</c>.</summary>
    private static string KindsOf(IReadOnlyList<string> prefabs, IReadOnlyList<string> components, IReadOnlyList<string> tags)
    {
        string made = prefabs.Count == 0 ? "" : components.Count > 0 ? prefabs[0] + ": " : prefabs[0];
        string holds = made + string.Join(", ", components);
        return tags.Count == 0 ? holds : (holds.Length > 0 ? holds + " [" : "[") + string.Join(" ", tags) + "]";
    }
}
