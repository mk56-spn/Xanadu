using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// 4-frame async GPU-&gt;CPU readback ring for Spine Outbox channels (Docs/xslang/spine.md §5, §7.2).
/// Never stalls on the GPU: copies outboxes into slot <c>frame % 4</c> at frame end and drains the
/// newest fence-completed slot into <see cref="IGpuBridgeBackend"/> at frame start.
/// </summary>
internal sealed class SpineReadbackRing : IDisposable
{
    public const int RingDepth = 4;

    private readonly GraphicsDevice _device;
    private readonly IReadOnlyList<SpineOutboxSlot> _outboxes;
    private readonly TransferBuffer?[] _slots = new TransferBuffer?[RingDepth];
    private readonly long[] _slotFrame = new long[RingDepth];
    private readonly uint[][] _slotBytes = new uint[RingDepth][];
    private readonly int[][] _slotCounts = new int[RingDepth][];
    private long _lastDrainedFrame = -1;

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

    public void DrainCompleted(long newestCompletedFrame, IGpuBridgeBackend bridge)
    {
        if (_outboxes.Count == 0 || newestCompletedFrame <= _lastDrainedFrame)
            return;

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
            return;

        _lastDrainedFrame = _slotFrame[newest];
        ReadOnlySpan<byte> mapped = tb.Map<byte>(cycle: false);
        int offset = 0;
        for (int k = 0; k < _outboxes.Count; k++)
        {
            int len = (int)_slotBytes[newest][k];
            if (len > 0 && offset + len <= mapped.Length)
                bridge.PublishOutbox(_outboxes[k].Name, mapped.Slice(offset, len), _slotCounts[newest][k]);
            offset += len;
        }
        tb.Unmap();
    }

    public void CopyOutboxes(CommandBuffer cmd, IReadOnlyList<Buffer> outboxBuffers, long frameIndex)
    {
        if (_outboxes.Count == 0 || outboxBuffers.Count == 0)
            return;

        int slot = (int)(frameIndex % RingDepth);
        uint totalBytes = 0;
        for (int k = 0; k < _outboxes.Count && k < outboxBuffers.Count; k++)
        {
            uint sz = outboxBuffers[k].Size;
            _slotBytes[slot][k] = sz;
            _slotCounts[slot][k] = _outboxes[k].Capacity;
            totalBytes += sz;
        }

        if (totalBytes == 0)
            return;

        if (_slots[slot] is null || _slots[slot]!.Size < totalBytes)
        {
            _slots[slot]?.Dispose();
            _slots[slot] = TransferBuffer.Create<byte>(_device, TransferBufferUsage.Download, totalBytes);
        }

        CopyPass copy = cmd.BeginCopyPass();
        uint dstOffset = 0;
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
