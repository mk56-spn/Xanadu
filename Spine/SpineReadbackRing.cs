using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// 4-frame async GPU-&gt;CPU readback ring for Spine Outbox channels.
/// Never stalls on the GPU: copies outboxes into slot <c>frame % 4</c> at frame end and drains the
/// newest fence-completed slot into <see cref="IGpuBridgeBackend"/> at frame start. Every slot also carries the
/// world meta's header first: the cap error words (<see cref="SpineWorldCap"/>), so the runner can tell a full world,
/// then the counters the gauges read (<see cref="SpineWorldGauges"/>).
/// </summary>
internal sealed class SpineReadbackRing : IDisposable
{
    public const int RingDepth = 4;
    private const uint HeaderBytes = SpinePlan.MetaHeaderBytes;

    private readonly GraphicsDevice _device;
    private readonly IReadOnlyList<SpineOutboxSlot> _outboxes;
    private readonly TransferBuffer?[] _slots = new TransferBuffer?[RingDepth];
    private readonly long[] _slotFrame = new long[RingDepth];
    private readonly uint[][] _slotBytes = new uint[RingDepth][];
    private readonly int[][] _slotCounts = new int[RingDepth][];
    private long _lastDrainedFrame = -1;

    /// <summary>The newest frame index whose header and outboxes were drained.</summary>
    public long LastDrainedFrame => _lastDrainedFrame;

    public SpineReadbackRing(GraphicsDevice device, IReadOnlyList<SpineOutboxSlot> outboxes)
    {
        _device = device;
        _outboxes = outboxes;
        for (int i = 0; i < RingDepth; i++)
        {
            _slotFrame[i] = -1;
            _slotBytes[i] = new uint[outboxes.Count];
            _slotCounts[i] = new int[outboxes.Count];
        }
    }

    /// <summary>Publishes the newest completed slot's outboxes; returns that frame's meta header (the cap error words first), or null if none is new.</summary>
    public uint[]? DrainCompleted(long newestCompletedFrame, IGpuBridgeBackend bridge)
    {
        if (newestCompletedFrame <= _lastDrainedFrame)
            return null;

        int newest = -1;
        for (int i = 0; i < RingDepth; i++)
        {
            if (_slotFrame[i] > _lastDrainedFrame && _slotFrame[i] <= newestCompletedFrame
                && (newest < 0 || _slotFrame[i] > _slotFrame[newest]))
            {
                newest = i;
            }
        }

        if (newest < 0 || _slots[newest] is not { } tb)
            return null;

        _lastDrainedFrame = _slotFrame[newest];
        ReadOnlySpan<byte> mapped = tb.Map<byte>(cycle: false);
        uint[] header = new uint[HeaderBytes / 4];
        for (int w = 0; w < header.Length; w++)
            header[w] = BitConverter.ToUInt32(mapped.Slice(4 * w, 4));
        int offset = (int)HeaderBytes;
        for (int k = 0; k < _outboxes.Count; k++)
        {
            int len = (int)_slotBytes[newest][k];
            if (len > 0 && offset + len <= mapped.Length)
                bridge.PublishOutbox(_outboxes[k].Name, mapped.Slice(offset, len), _slotCounts[newest][k]);
            offset += len;
        }
        tb.Unmap();
        bridge.PublishFrame(_lastDrainedFrame);
        return header;
    }

    /// <summary>Copies the header and the outboxes into this frame's slot: of each, only the rows something reads (<see cref="IGpuBridgeBackend.OutboxRows"/>).</summary>
    public void CopyOutboxes(CommandBuffer cmd, Buffer worldMeta, IReadOnlyList<Buffer> outboxBuffers, long frameIndex, IGpuBridgeBackend bridge)
    {
        int slot = (int)(frameIndex % RingDepth);
        uint totalBytes = HeaderBytes;
        for (int k = 0; k < _outboxes.Count && k < outboxBuffers.Count; k++)
        {
            uint stride = (uint)Math.Max(_outboxes[k].Stride, 1);
            int rows = bridge.OutboxRows(_outboxes[k].Name, (int)(outboxBuffers[k].Size / stride));
            uint sz = (uint)rows * stride;
            _slotBytes[slot][k] = sz;
            _slotCounts[slot][k] = rows;
            totalBytes += sz;
        }

        if (_slots[slot] is null || _slots[slot]!.Size < totalBytes)
        {
            _slots[slot]?.Dispose();
            _slots[slot] = SpineAlloc.Transfer(_device, "spine:outbox-readback", "the outbox readback", TransferBufferUsage.Download, totalBytes);
        }

        // The copies read apart: one barrier ahead of them all, not the device layer's before each.
        DeviceLayer.Barrier(cmd);
        DeviceLayer.AutoSync(cmd, false);
        CopyPass copy = cmd.BeginCopyPass();
        copy.DownloadFromBuffer(
            new BufferRegion { Buffer = worldMeta.Handle, Offset = 0, Size = HeaderBytes },
            new TransferBufferLocation { TransferBuffer = _slots[slot]!.Handle, Offset = 0 });
        uint dstOffset = HeaderBytes;
        for (int k = 0; k < _outboxes.Count && k < outboxBuffers.Count; k++)
        {
            uint sz = _slotBytes[slot][k];
            if (sz == 0) continue;
            copy.DownloadFromBuffer(
                new BufferRegion { Buffer = outboxBuffers[k].Handle, Offset = 0, Size = sz },
                new TransferBufferLocation { TransferBuffer = _slots[slot]!.Handle, Offset = dstOffset });
            dstOffset += sz;
        }
        cmd.EndCopyPass(copy);
        DeviceLayer.AutoSync(cmd, true);
        _slotFrame[slot] = frameIndex;
    }

    public void Dispose()
    {
        for (int i = 0; i < RingDepth; i++)
        {
            _slots[i]?.Dispose();
            _slots[i] = null;
        }
    }
}
