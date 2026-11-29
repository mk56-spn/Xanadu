using MoonWorks.Graphics;
using Xanadu.Rendering.Kept;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;
using Buffer = MoonWorks.Graphics.Buffer;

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

    /// <summary>
    /// An empty ring for a graph that reports something; null otherwise. A slot is made the first time it is copied into,
    /// and made again bigger when a list the host sizes grew past it.
    /// </summary>
    public static TransferBuffer?[]? Make(CompiledBuild build)
    {
        for (int k = 0; k < build.Bytes.Length; k++)
            if (build.Shape.Buffers[k].Reported)
                return new TransferBuffer?[Late];
        return null;
    }

    /// <summary>
    /// Reads the newest slot of <paramref name="material"/>'s ring whose frame the GPU has finished (up to
    /// <paramref name="finished"/>) and that wasn't read yet into its reports: the frame after the GPU wrote it, as a rule.
    /// </summary>
    public static void Read(CanvasMaterial material, ref BuildBuffers kept, CompiledBuild build, long finished)
    {
        if (kept.Reports is not { } ring || kept.ReportedAt is not { } at || kept.ReportedBytes is not { } sizes)
            return;

        int newest = -1;
        for (int slot = 0; slot < Late; slot++)
            if (at[slot] > kept.ReadFrame && at[slot] <= finished && (newest < 0 || at[slot] > at[newest]))
                newest = slot;
        if (newest < 0 || ring[newest] is not { } held)
            return;

        long frame = kept.ReadFrame = at[newest];
        ReadOnlySpan<byte> bytes = held.Map<byte>(cycle: false);
        int offset = 0;
        for (int k = 0; k < build.Bytes.Length; k++)
        {
            if (!build.Shape.Buffers[k].Reported)
                continue;
            int length = (int)sizes[newest][k];
            material.Report(build.Shape.Buffers[k].Name, bytes.Slice(offset, length));
            if (build.Shape.Buffers[k].Name == GpuLaps.List)
                GpuLaps.Read(material.Shader, bytes.Slice(offset, length), frame);
            offset += length;
        }

        held.Unmap();
    }

    /// <summary>
    /// Copies this frame's reported buffers into the next slot of the ring, after the frame's last node. A slot comes
    /// round again <see cref="Late"/> frames on, past the frames SDL_GPU keeps in flight, so its last copy is done.
    /// </summary>
    public static void Run(GraphicsDevice device, CommandBuffer commands, ref BuildBuffers kept, CompiledBuild build, HostLists lists, long frame)
    {
        if (kept.Reports is not { } ring)
            return;
        kept.ReportedAt ??= new long[Late];
        kept.ReportedBytes ??= new uint[Late][];
        int slot = (int)(frame % Late);
        uint[] sizes = kept.ReportedBytes[slot] ??= new uint[build.Bytes.Length];

        uint total = 0;
        for (int k = 0; k < build.Bytes.Length; k++)
        {
            sizes[k] = build.Shape.Buffers[k].Reported ? Bytes(build, k, lists, kept.Buffers[k]) : 0;
            total += sizes[k];
        }

        if (ring[slot] is not { } into || into.Size < total)
        {
            // Its last copy is done: it comes round Late frames on.
            ring[slot]?.Dispose();
            ring[slot] = into = TransferBuffer.Create<byte>(device, "graph reports", TransferBufferUsage.Download,
                Math.Max(total, (ring[slot]?.Size ?? 0) * 2));
        }

        CopyPass copy = commands.BeginCopyPass();
        uint offset = 0;
        for (int k = 0; k < build.Bytes.Length; k++)
        {
            if (sizes[k] == 0)
                continue;
            copy.DownloadFromBuffer(new BufferRegion(kept.Buffers[k], 0, sizes[k]), new TransferBufferLocation(into.Handle, offset));
            offset += sizes[k];
        }

        commands.EndCopyPass(copy);
        kept.ReportedAt[slot] = frame;
    }

    /// <summary>A reported buffer's bytes: as declared, or as long as the host sized it, never past the buffer.</summary>
    private static uint Bytes(CompiledBuild build, int k, HostLists lists, Buffer buffer)
    {
        long bytes = build.Shape.Buffers[k].HostSized ? Math.Max(lists.LengthOf(build.Shape.Buffers[k].Name), 0) * (long)build.Bytes[k] : build.Bytes[k];
        return (uint)Math.Min((bytes + 3) / 4 * 4, buffer.Size);
    }
}
