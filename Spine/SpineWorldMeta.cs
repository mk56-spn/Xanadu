using System;
using System.Runtime.InteropServices;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>The world meta's words the host clears (Docs/xslang/spine.md §10.6): a report it has dealt with, and a hold it has made room for.</summary>
internal sealed class SpineWorldMeta(Buffer buffer, SpineUploads uploads)
{
    public Buffer Buffer { get; } = buffer;

    /// <summary>Clears one cap's error word.</summary>
    public void ClearError(SpineWorldCap cap) => Clear((int)cap);

    /// <summary>Lets a held world go on: there is room now for what its playback waited for, or the step that had not begun (<paramref name="again"/>).</summary>
    public void Release(bool again)
    {
        foreach (SpineWorldCap cap in (ReadOnlySpan<SpineWorldCap>)
                 [SpineWorldCap.Ids, SpineWorldCap.Fold, SpineWorldCap.Changes, SpineWorldCap.Archetypes, SpineWorldCap.Relations, SpineWorldCap.Pool])
            ClearError(cap);
        Clear(SpineWorldLayout.HeldWord);
        if (again)
            Clear(SpineWorldLayout.PlaybackPendingWord);
    }

    private void Clear(int word)
    {
        uint zero = 0;
        uploads.Add(Buffer, (uint)(4 * word), MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref zero, 1)));
    }
}
