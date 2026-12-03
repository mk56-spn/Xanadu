using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>Pointer list indices held by an SSA value itself (<see cref="Self"/>) or nested inside its struct fields.</summary>
internal sealed class PtrTree
{
    public HashSet<int>? Self;
    public Dictionary<uint, PtrTree>? Fields;

    public bool AddSelf(int k) => (Self ??= []).Add(k);

    public PtrTree Field(uint index)
    {
        Fields ??= [];
        if (!Fields.TryGetValue(index, out PtrTree? child))
            Fields[index] = child = new PtrTree();
        return child;
    }

    public bool MergeFrom(PtrTree other)
    {
        bool grew = false;
        if (other.Self is not null)
        {
            Self ??= [];
            foreach (int k in other.Self)
                grew |= Self.Add(k);
        }
        if (other.Fields is not null)
            foreach ((uint f, PtrTree child) in other.Fields)
                grew |= Field(f).MergeFrom(child);
        return grew;
    }

    public PtrTree? Follow(ReadOnlySpan<uint> indices)
    {
        PtrTree? current = this;
        foreach (uint idx in indices)
        {
            if (current.Fields is null || !current.Fields.TryGetValue(idx, out current))
                return null;
        }
        return current;
    }
}
