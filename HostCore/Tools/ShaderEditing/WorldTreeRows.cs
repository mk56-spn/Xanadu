using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The WORLD tree's rows (<c>ide.world</c>'s <c>ideEntities</c>) from a listing of the game's world
/// (<see cref="SpineListings"/>): its entities in pre-order of their entity tree (roots by id, children in their order;
/// an entity whose parent wasn't listed is a root), each named by its id and, in short, its components and tags
/// (<c>#12 Transform, Sprite [hit]</c>, so the tree's filter finds them by either), keyed by its id + 1. The entity
/// INSPECT has picked is the current one; the first list after the pick changed opens its parents, so it shows.
/// </summary>
internal sealed class WorldTreeRows
{
    private IdeFileRow[] _rows = [];
    private uint _shownPick;

    /// <summary>The rows made last.</summary>
    public IdeFileRow[] Rows => _rows;

    /// <summary>Makes the rows of <paramref name="listing"/> with <paramref name="picked"/> (its id + 1; 0 none) current; true when they changed.</summary>
    public bool Show(SpineListing listing, uint picked)
    {
        var byId = new Dictionary<uint, SpineListed>(listing.Entities.Count);
        foreach (SpineListed e in listing.Entities)
            byId[e.Id] = e;
        var children = new Dictionary<uint, List<SpineListed>>();
        var roots = new List<SpineListed>();
        foreach (SpineListed e in listing.Entities)
        {
            if (e.Parent is { } p && byId.ContainsKey(p))
                (children.TryGetValue(p, out var list) ? list : children[p] = []).Add(e);
            else
                roots.Add(e);
        }
        // The pick's parents open in the first list holding it after it changed, and only then: the user may fold them after.
        var reveal = new HashSet<uint>();
        if (picked != _shownPick && (picked == 0 || byId.ContainsKey(picked - 1)))
        {
            uint? p = picked != 0 ? byId[picked - 1].Parent : null;
            while (p is { } id && byId.TryGetValue(id, out SpineListed? up) && reveal.Add(id))
                p = up.Parent;
            _shownPick = picked;
        }

        var rows = new List<IdeFileRow>(listing.Entities.Count);
        var stack = new Stack<(SpineListed Entity, uint Parent)>();
        foreach (SpineListed root in roots.OrderByDescending(r => r.Id))
            stack.Push((root, IdeFileRow.None));
        while (stack.Count > 0)
        {
            (SpineListed e, uint parent) = stack.Pop();
            uint place = (uint)rows.Count;
            bool branch = children.TryGetValue(e.Id, out var kids);
            rows.Add(new IdeFileRow
            {
                Name = IdeFileRow.Name48.Of(NameOf(e)),
                Parent = parent,
                Key = e.Id + 1,
                Flags = IdeFileRow.Pickable | (branch ? IdeFileRow.Branch : 0) | (e.Id + 1 == picked ? IdeFileRow.Current : 0)
                        | (reveal.Contains(e.Id) ? IdeFileRow.Reveal : 0),
            });
            if (branch)
                foreach (SpineListed kid in kids!.OrderByDescending(k => k.Place).ThenByDescending(k => k.Id))
                    stack.Push((kid, place));
        }
        IdeFileRow[] made = [.. rows];
        if (MemoryMarshal.AsBytes(made.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(_rows.AsSpan())))
            return false;
        _rows = made;
        return true;
    }

    /// <summary>An entity's row name: <c>#id</c>, its components, its tags in brackets.</summary>
    public static string NameOf(SpineListed e)
    {
        string name = $"#{e.Id}";
        if (e.Components.Count > 0)
            name += " " + string.Join(", ", e.Components);
        if (e.Tags.Count > 0)
            name += " [" + string.Join(" ", e.Tags) + "]";
        return name;
    }
}
