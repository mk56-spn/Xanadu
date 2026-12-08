using System.Collections.Generic;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// What a reader on the GPU needs to walk a Spine world without any of it coming back to the CPU: the device
/// addresses of its meta block and presence bits, and the plan's layout. Never the world's contents.
/// </summary>
/// <param name="Meta">The world meta block (<c>SpineWorldMeta</c>: GPU spawn cursor first).</param>
/// <param name="Presence">Presence bits, <c>kind * PresenceWords + id / 32</c>.</param>
/// <param name="Entities">Ids the world holds.</param>
/// <param name="PresenceWords">Words a kind's bits take.</param>
/// <param name="Components">Kinds below this are components; from it on, tags.</param>
/// <param name="Kinds">Kind names by kind number.</param>
/// <param name="CpuEnd">Ids below this are mirrored from the CPU this frame.</param>
public sealed record SpineWorldView(
    ulong Meta,
    ulong Presence,
    int Entities,
    int PresenceWords,
    int Components,
    IReadOnlyList<string> Kinds,
    uint CpuEnd);
