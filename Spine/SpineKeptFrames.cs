using System;
using System.Collections.Generic;
using Xanadu.GpuBridge;

namespace Xanadu.Spine;

/// <summary>One frame of a world: what the CPU sent it, its clock and what of the frame list it runs.</summary>
internal sealed class SpineKeptFrame
{
    private readonly List<StagedInbox> _inboxes = [];
    private readonly List<StagedScalar> _scalars = [];
    private readonly List<StagedBuffer> _buffers = [];
    private byte[] _bytes = [];
    private int _used;

    /// <summary>The run it was last recorded in.</summary>
    public long Run { get; set; }

    /// <summary>Its number, which the world says of the frame it is held in.</summary>
    public uint Number { get; set; }

    public SpineFrameUniform Uniform;
    public SpineBegins Begins { get; set; }

    /// <summary>The rounds of <c>FixedStep</c> it records.</summary>
    public int Steps { get; set; }

    public DebugStepCut? Cut { get; set; }

    public IReadOnlyList<StagedInbox> Inboxes => _inboxes;
    public IReadOnlyList<StagedScalar> Scalars => _scalars;
    public IReadOnlyList<StagedBuffer> Buffers => _buffers;

    /// <summary>Takes what the CPU sent since the last frame, copied: the bridge writes the next frame's rows where these were.</summary>
    public void Take(IGpuBridgeBackend bridge)
    {
        _inboxes.Clear();
        _scalars.Clear();
        _buffers.Clear();
        _used = 0;
        foreach (StagedInbox inbox in bridge.TakeStagedInboxes())
            _inboxes.Add(inbox with { Bytes = Copy(inbox.Bytes) });
        foreach (StagedScalar scalar in bridge.TakeStagedScalars())
            _scalars.Add(scalar with { Bytes = Copy(scalar.Bytes) });
        _buffers.AddRange(bridge.TakeStagedBuffers()); // A fill's bytes are its own.
    }

    private ReadOnlyMemory<byte> Copy(ReadOnlyMemory<byte> bytes)
    {
        // The rows copied so far keep the array they are in.
        if (_used + bytes.Length > _bytes.Length)
            (_bytes, _used) = (new byte[Math.Max(bytes.Length, 2 * _bytes.Length)], 0);
        Memory<byte> to = _bytes.AsMemory(_used, bytes.Length);
        bytes.CopyTo(to);
        _used += bytes.Length;
        return to;
    }
}

/// <summary>
/// The frames recorded but not yet known to have run whole. A world held for want of room (Docs/xslang/spine.md §10.6) stands
/// still from that step on, through the frames already on their way to the GPU: once there is room the held one is finished
/// and those after it are recorded again, each with its own rows and clock, so the world never misses a frame.
/// </summary>
internal sealed class SpineKeptFrames
{
    private readonly List<SpineKeptFrame> _frames = [];
    private readonly Stack<SpineKeptFrame> _spare = [];
    private uint _number;

    /// <summary>The held frame, then those after it; empty while nothing is held.</summary>
    public IReadOnlyList<SpineKeptFrame> All => _frames;

    public SpineKeptFrame Next()
    {
        SpineKeptFrame frame = _spare.TryPop(out SpineKeptFrame? spare) ? spare : new SpineKeptFrame();
        frame.Number = ++_number;
        _frames.Add(frame);
        return frame;
    }

    /// <summary>The frames recorded up to <paramref name="run"/> ran whole.</summary>
    public void Ran(long run) => Drop(_frames.FindIndex(f => f.Run > run));

    /// <summary>The world is held in the frame numbered <paramref name="number"/>: those before it ran whole.</summary>
    public void Held(uint number) => Drop(Math.Max(_frames.FindIndex(f => f.Number == number), 0));

    /// <summary>The world starts over: no frame of the one before matters.</summary>
    public void Clear() => Drop(-1);

    private void Drop(int count)
    {
        count = count < 0 ? _frames.Count : count;
        for (int i = 0; i < count; i++)
            _spare.Push(_frames[i]);
        _frames.RemoveRange(0, count);
    }
}
