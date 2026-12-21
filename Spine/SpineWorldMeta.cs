using System;
using System.Runtime.InteropServices;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>The world meta's words the host sets (Docs/xslang/spine.md §10.6): the pool's size, and a report it has dealt with cleared.</summary>
internal sealed class SpineWorldMeta(Buffer buffer, SpineUploads uploads)
{
    public Buffer Buffer { get; } = buffer;

    /// <summary>Clears one cap's error word.</summary>
    public void ClearError(SpineWorldCap cap) => Set((int)cap, 0u);

    /// <summary>Clears the pending playback's state (a carry or snapshot replaces the world).</summary>
    public void ClearPlaybackPending() => Set(SpineWorldLayout.PlaybackPendingWord, 0u, 0u, 0u);

    /// <summary>The heap pool's capacity (after the init pass writes the plan's own).</summary>
    public void SetPoolBytes(long poolBytes) => Set(SpineWorldLayout.PoolBytesWord, checked((uint)poolBytes));

    private void Set(int word, params ReadOnlySpan<uint> values) => uploads.Add(Buffer, (uint)(4 * word), MemoryMarshal.AsBytes(values));
}
