using Xanadu.Core.Storage;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host;

/// <summary>
/// World edits (<see cref="SpineEdit"/>, Docs/engine.md step 4) to and from a world's GPU edit step: a frame's edits go
/// out as rows of its edit inbox, and its outbox says how the last went and what the undo journal holds. Only the IDE's
/// builds take edits (<see cref="SpineEdits.In"/>); elsewhere both do nothing.
/// </summary>
internal static class SpineWorldEdits
{
    private static readonly InboxId<uint> Inbox = new(SpineEdits.Inbox);
    private static readonly OutboxId<uint> Outbox = new(SpineEdits.Outbox);

    /// <summary>Sends <paramref name="edits"/> for the next frame, in order; those naming what the plan lacks are left out.</summary>
    public static void Send(IGpuBridge bridge, SpinePlan plan, SpineEdit[] edits)
    {
        if (edits.Length == 0 || !SpineEdits.In(plan))
            return;
        uint[] rows = SpineEdits.Rows(plan, edits);
        if (rows.Length > 0)
            rows.CopyTo(bridge.WriteInbox(Inbox, rows.Length));
    }

    /// <summary>The journal and the last edit's outcome as last reported; null before any report, or in a build without edits.</summary>
    public static SpineEdits.Status? Status(IGpuBridge bridge, SpinePlan plan) =>
        SpineEdits.In(plan) ? SpineEdits.StatusOf(bridge.ReadOutbox(Outbox)) : null;
}
