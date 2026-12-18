using System;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What DATA shows of a running Spine world (Docs/engine.md §4): the bytes of the list or pool it watches, asked back
/// through the world's own readback (<see cref="IGpuBridge.AskBuffer"/>, copied after a frame and taken once its fence
/// is done: never a GPU wait). One ask is out at a time. While the world runs it asks again once the answer is in (at most
/// every <see cref="EveryMs"/>); while it is held it asks once for the held frame, which the world runs again for it
/// (<see cref="Asks"/>), and again only when a frame runs (a step, an edit, a seek).
/// </summary>
internal sealed class SpineDataRead
{
    private const long EveryMs = 50;
    /// <summary>Runs after which an ask still unanswered is asked again (a buffer save can take the answer).</summary>
    private const long Lost = 8;

    private string? _wanted;
    private (string Asked, string Type, long Rows, BufferLayout Layout)? _slot;
    private long _askedRun = -1, _heardRun = -1, _askedAt;
    private bool _waiting;

    /// <summary>The watched name (as RESOURCES shows it) the last bytes are of; null when none came back yet.</summary>
    public string? Name { get; private set; }

    /// <summary>The watched list's or pool's whole rows as the world last sent them; null while none came.</summary>
    public byte[]? Bytes { get; private set; }

    /// <summary>The watched list's or pool's row type, its rows and their layout; null when the world has no list or pool so named.</summary>
    public (string Type, long Rows, BufferLayout Layout)? Slot => _slot is { } s ? (s.Type, s.Rows, s.Layout) : null;

    /// <summary>The world's frame the bytes are of, when it is held; null while it runs.</summary>
    public long? Frame { get; private set; }

    /// <summary>Whether a held world has to run its frame again to answer.</summary>
    public bool Asks { get; private set; }

    /// <summary>What DATA watches now in <paramref name="plan"/>'s world: a list or pool by its RESOURCES name, or null (DATA closed, a canvas stack).</summary>
    public void Want(string? name, SpinePlan? plan)
    {
        if (name == _wanted)
            return;
        _wanted = name;
        (Bytes, Name, Frame, _heardRun) = (null, null, null, -1);
        _slot = name is not null && plan is not null ? SpineRows.Find(plan, name) : null;
    }

    /// <summary>Each host frame, after the world's readbacks were taken in: takes the answer, then asks again when due.</summary>
    public void Read(IGpuBridge bridge, SpinePlan plan, long runs, WorldRun run)
    {
        Asks = false;
        if (_wanted is null)
            return;
        _slot = SpineRows.Find(plan, _wanted);
        if (_slot is not { } slot)
            return;
        if (_waiting)
        {
            if (bridge.TakeBuffer(slot.Asked) is { } bytes)
            {
                (Bytes, Name, _waiting, _heardRun) = (bytes, _wanted, false, runs);
                Frame = run.Paused ? run.Ran : null;
            }
            else if (runs - _askedRun > Lost)
                _waiting = false;
        }
        if (_waiting)
        {
            Asks = run.Paused && runs <= _askedRun;
            return;
        }
        // Held: the bytes stand until a frame runs. Running: again, but not more often than EveryMs.
        bool stale = Name != _wanted || runs > _heardRun;
        long now = Environment.TickCount64;
        if (!stale || (!run.Paused && now - _askedAt < EveryMs))
            return;
        bridge.AskBuffer(slot.Asked);
        (_waiting, _askedRun, _askedAt) = (true, runs, now);
        Asks = run.Paused;
    }
}
