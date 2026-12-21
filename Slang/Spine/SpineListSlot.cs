using System.Collections.Generic;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>One system-local list: its generated name, BDA slot, row stride and rows, those a new world's ids take among them.</summary>
public sealed record SpineListSlot(string Name, string Type, int BdaSlot, int Stride, int Capacity)
{
    /// <summary>The rows it takes for the world's ids, when its size is the world's.</summary>
    public SpineRowsPerIds? PerIds { get; init; }

    /// <summary>The bytes it takes in a world that has gone from <paramref name="first"/> ids to <paramref name="ids"/>.</summary>
    public uint Bytes(int first, int ids) =>
        checked((uint)System.Math.Max(16L, ((long)Capacity + (PerIds is { } per ? per.For(ids) - per.For(first) : 0)) * Stride));

    /// <summary>Its row's leaves by name (<see cref="SpineRows"/>; "" for a type that is no struct), empty before reflection reads them.</summary>
    public IReadOnlyDictionary<string, SpineFieldSlot> Fields { get; init; } = new Dictionary<string, SpineFieldSlot>();

    /// <summary>The name its source gives it (<c>system.name</c>; generated code says <c>system__name</c>).</summary>
    public string Shown => Name.Replace("__", ".");
}
