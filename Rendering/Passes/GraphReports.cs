using MoonWorks.Graphics;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering.Passes;

/// <summary>
/// A graph's <c>[Reported]</c> lists and stored values, read back for the host without waiting on the GPU: each frame the
/// ones of every material that ran are copied into the next slot of a ring of download buffers, and at the start of a
/// frame the newest slot the GPU has finished (<see cref="FinishedFrames"/>) is read into the material's
/// <see cref="CanvasMaterial.Reports"/>.
/// </summary>
internal static class GraphReports
{
    /// <summary>Slots in the ring: more than the frames SDL_GPU keeps in flight, so a slot is free when it comes round.</summary>
    public const int Late = 4;

    /// <summary>The ring for a graph that reports something; null otherwise.</summary>
    public static TransferBuffer[]? Make(GraphicsDevice device, CompiledBuild build)
    {
        uint bytes = 0;
        for (int k = 0; k < build.Bytes.Length; k++)
            if (build.Shape.Buffers[k].Reported)
                bytes += Bytes(build, k);
        if (bytes == 0)
            return null;
        var ring = new TransferBuffer[Late];
        for (int slot = 0; slot < Late; slot++)
            ring[slot] = TransferBuffer.Create<byte>(device, "graph reports", TransferBufferUsage.Download, bytes);
        return ring;
    }

    /// <summary>
    /// Reads the newest slot of <paramref name="material"/>'s ring whose frame the GPU has finished (up to
    /// <paramref name="finished"/>) and that wasn't read yet into its reports: the frame after the GPU wrote it, as a rule.
    /// </summary>
    public static void Read(CanvasMaterial material, ref BuildBuffers kept, CompiledBuild build, long finished)
    {
        if (kept.Reports is not { } ring || kept.ReportedAt is not { } at)
            return;

        int newest = -1;
        for (int slot = 0; slot < Late; slot++)
            if (at[slot] > kept.ReadFrame && at[slot] <= finished && (newest < 0 || at[slot] > at[newest]))
                newest = slot;
        if (newest < 0)
            return;

        kept.ReadFrame = at[newest];
        ReadOnlySpan<byte> held = ring[newest].Map<byte>(cycle: false);
        int offset = 0;
        for (int k = 0; k < build.Bytes.Length; k++)
        {
            if (!build.Shape.Buffers[k].Reported)
                continue;
            int bytes = (int)Bytes(build, k);
            material.Report(build.Shape.Buffers[k].Name, held.Slice(offset, bytes));
            offset += bytes;
        }

        ring[newest].Unmap();
    }

    /// <summary>
    /// Copies this frame's reported buffers into the next slot of the ring, after the frame's last node. A slot comes
    /// round again <see cref="Late"/> frames on, past the frames SDL_GPU keeps in flight, so its last copy is done.
    /// </summary>
    public static void Run(CommandBuffer commands, ref BuildBuffers kept, CompiledBuild build, long frame)
    {
        if (kept.Reports is not { } ring)
            return;
        kept.ReportedAt ??= new long[Late];
        int slot = (int)(frame % Late);

        CopyPass copy = commands.BeginCopyPass();
        uint offset = 0;
        for (int k = 0; k < build.Bytes.Length; k++)
        {
            if (!build.Shape.Buffers[k].Reported)
                continue;
            uint bytes = Bytes(build, k);
            copy.DownloadFromBuffer(new BufferRegion(kept.Buffers[k], 0, bytes), new TransferBufferLocation(ring[slot].Handle, offset));
            offset += bytes;
        }

        commands.EndCopyPass(copy);
        kept.ReportedAt[slot] = frame;
    }

    private static uint Bytes(CompiledBuild build, int k) => (uint)((build.Bytes[k] + 3) / 4 * 4);
}
