using System;
using System.Collections.Generic;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>
/// One <c>pool Buffer</c>: its BDA slot, row type and stride, slots and rows a slot (the buffer holds
/// <c>Count * Rows</c> rows), the shader data file it is filled from and saved to, or null, and the asset file under
/// <c>Assets/</c> whose raw bytes fill it read-only (<c>bytes:</c>), or null.
/// </summary>
public sealed record SpineBufferSlot(string Name, string Type, int BdaSlot, int Stride, int Count, int Rows, string? File, string? Asset)
{
    /// <summary>Every row of every slot.</summary>
    public long Bytes => (long)Stride * Count * Rows;

    /// <summary>Working memory: kept across frames, but not snapshotted, carried or shown.</summary>
    public bool Scratch { get; init; }

    /// <summary>Kept in snapshots, but left out when two runs are compared (<c>[Uncompared]</c>): its rows lie in the order threads ran, or go by the frames there were.</summary>
    public bool Uncompared { get; init; }

    /// <summary>For <c>pool List</c>, the companion <c>uint</c> buffer holding the live used row count per slot.</summary>
    public string? CountBuffer { get; init; }

    /// <summary>Whether this pool is a <c>pool List</c> tracking its used row count.</summary>
    public bool IsList => CountBuffer is not null;

    /// <summary>A frame-list singleton's row, or its entity's handle.</summary>
    public bool Singleton => Name.StartsWith(FrameCompiler.SingletonPrefix, StringComparison.Ordinal);

    /// <summary>Its name as the code says it: a singleton's own.</summary>
    public string Shown => Singleton ? Name[FrameCompiler.SingletonPrefix.Length..] : Name;

    /// <summary>The engine's own bookkeeping, or working memory: nothing to show.</summary>
    public bool Hidden => Scratch || Name.StartsWith(FrameCompiler.MadePrefix, StringComparison.Ordinal) || Name.StartsWith("_spineListLen_", StringComparison.Ordinal);

    /// <summary>Its row's leaves by name (<see cref="SpineRows"/>; "" for a type that is no struct), empty before reflection reads them.</summary>
    public IReadOnlyDictionary<string, SpineFieldSlot> Fields { get; init; } = new Dictionary<string, SpineFieldSlot>();
}
