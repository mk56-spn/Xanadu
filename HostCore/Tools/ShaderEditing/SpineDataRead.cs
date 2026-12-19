using System;
using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using XSlang.Compiler;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What DATA shows of a running Spine world (Docs/engine.md §4): the rows of the list, pool, event, relation, component or
/// tag it watches (<see cref="SpineRows"/>), or an image of the Surface pool, asked back through the world's own readback
/// (<see cref="IGpuBridge.RequestBuffer"/>, <see cref="IGpuBridge.RequestSurface"/>: copied after a frame and taken once its fence
/// is done, never a GPU wait). One ask is out at a time. While the world runs it asks again once the answer is in (at most
/// every <see cref="RowsEveryMs"/>, an image every <see cref="ImageEveryMs"/>); while it is held it asks once for the held
/// frame, which the world runs again for it (<see cref="Requests"/>), and again only when a frame runs (a step, an edit, a
/// seek) or DATA looks elsewhere. A list or pool comes whole, an event's or relation's rows with their count (an event's
/// as this frame left them); a component's entities a window at a time
/// (<see cref="SpineKindRows"/>), around the rows DATA shows (<see cref="Look"/>).
/// </summary>
internal sealed class SpineDataRead
{
    private const long RowsEveryMs = 50, ImageEveryMs = 100;
    /// <summary>Runs after which an ask still unanswered is asked again (a buffer save can take the answer).</summary>
    private const long Lost = 8;

    private string? _wanted;
    private SpinePlan? _plan;
    private long _requestedRun = -1, _readRun = -1, _requestedAt, _lookFirst;
    private int _lookRows;
    private bool _waiting, _kindRequested;
    private uint _number;

    /// <summary>The watched name (as RESOURCES shows it) the last rows or image are of; null when none came back yet.</summary>
    public string? Name { get; private set; }

    /// <summary>The watched rows as the world last sent them, whole rows from row <see cref="First"/>; null while none came.</summary>
    public byte[]? Bytes { get; private set; }

    /// <summary>The row <see cref="Bytes"/> start at: 0 but for a component's or tag's window.</summary>
    public long First { get; private set; }

    /// <summary>How many rows there are in all; null while only the GPU knows (a kind's, an event's or a relation's before they came).</summary>
    public long? Rows { get; private set; }

    /// <summary>What the watched rows are; null when the world has no such list, pool, event, relation, component or tag.</summary>
    public SpineRowSource? Slot { get; private set; }

    /// <summary>The watched Surface pool; null when what is watched is none.</summary>
    public SpineSurfacePool? Pool { get; private set; }

    /// <summary>The watched pool's image as the world last sent it; null while none came.</summary>
    public SurfaceImage? Image { get; private set; }

    /// <summary>Which of the pool's images DATA shows.</summary>
    public int Index { get; private set; }

    /// <summary>The world's frame the answer is of, when it is held; null while it runs.</summary>
    public long? Frame { get; private set; }

    /// <summary>Whether a held world has to run its frame again to answer.</summary>
    public bool Requests { get; private set; }

    /// <summary>What DATA watches now in <paramref name="plan"/>'s world, by its RESOURCES name, or null (DATA closed, a canvas stack).</summary>
    public void Watch(string? name, SpinePlan? plan)
    {
        if (name == _wanted)
            return;
        (_wanted, Name, Bytes, Image, Frame, First, Index) = (name, null, null, null, null, 0, 0);
        (_lookFirst, _lookRows) = (0, 0);
        Find(plan);
    }

    /// <summary>The rows DATA shows now: a component's window is asked for around them.</summary>
    public void Look(long first, int rows) => (_lookFirst, _lookRows) = (first, rows);

    /// <summary>Shows the pool's image <paramref name="by"/> places on, around its ends.</summary>
    public void Turn(int by)
    {
        if (Pool is { } pool)
            Index = ((Index + by) % pool.Count + pool.Count) % pool.Count;
    }

    private void Find(SpinePlan? plan)
    {
        (_plan, _waiting, _readRun) = (plan, false, -1);
        Slot = _wanted is not null && plan is not null ? SpineRows.Find(plan, _wanted) : null;
        Pool = _wanted is not null ? plan?.SurfacePools.FirstOrDefault(p => p.Name == _wanted) : null;
        Rows = Slot?.Rows;
        Index = Math.Min(Index, Math.Max(0, (Pool?.Count ?? 1) - 1));
    }

    /// <summary>Each host frame, after the world's readbacks were taken in: takes the answer, then asks again when due.</summary>
    public void Read(IGpuBridge bridge, SpinePlan plan, long runs, WorldRun run)
    {
        Requests = false;
        if (_wanted is not null && !ReferenceEquals(plan, _plan))
            Find(plan);
        if (_waiting && Take(bridge))
        {
            (Name, _waiting, _readRun) = (_wanted, false, runs);
            Frame = run.Paused ? run.Ran : null;
        }
        else if (_waiting && runs - _requestedRun > Lost)
            _waiting = false;
        // Answered or not wanted any more: the world stops writing a kind's rows.
        if (_kindRequested && !_waiting)
        {
            bridge.SetScalar(SpineKindRows.Request, 0u);
            _kindRequested = false;
        }
        if (_wanted is null || (Slot is null && Pool is null))
            return;
        if (_waiting)
        {
            Requests = run.Paused && runs <= _requestedRun;
            return;
        }
        // Held: the answer stands until a frame runs. Running: again, but not more often than the limit.
        bool elsewhere = Name != _wanted || !Holds();
        long now = Environment.TickCount64;
        if (!elsewhere && (runs <= _readRun || (!run.Paused && now - _requestedAt < (Pool is null ? RowsEveryMs : ImageEveryMs))))
            return;
        Request(bridge);
        (_waiting, _requestedRun, _requestedAt) = (true, runs, now);
        Requests = run.Paused;
    }

    /// <summary>Whether the last answer holds what DATA looks at: the image shown, or every row shown.</summary>
    private bool Holds()
    {
        if (Pool is not null)
            return Image?.Index == Index;
        if (Slot is not { Kind: not null } slot || Bytes is not { } bytes)
            return true;
        long last = Math.Min(_lookFirst + _lookRows, Rows ?? 0);
        return _lookFirst >= First && last <= First + bytes.Length / slot.Layout.Stride;
    }

    private void Request(IGpuBridge bridge)
    {
        if (Pool is { } pool)
        {
            bridge.TakeSurface(pool.Name);
            bridge.RequestSurface(pool.Name, Index);
            return;
        }
        if (Slot is not { } slot)
            return;
        if (slot.Kind is { } kind)
        {
            int room = SpineKindRows.WindowRows(slot.Stride) - _lookRows;
            bridge.SetScalar(SpineKindRows.Request, _number = _number == uint.MaxValue ? 1u : _number + 1u);
            bridge.SetScalar(SpineKindRows.Kind, (uint)kind);
            bridge.SetScalar(SpineKindRows.First, (uint)Math.Max(0, _lookFirst - Math.Max(0, room / 2)));
            _kindRequested = true;
        }
        // An answer nobody took (DATA looked elsewhere meanwhile) is an old frame's.
        bridge.TakeBuffer(slot.Requested);
        bridge.RequestBuffer(slot.Requested);
    }

    /// <summary>Takes the answer in when it is there.</summary>
    private bool Take(IGpuBridge bridge)
    {
        if (Pool is { } pool)
        {
            if (bridge.TakeSurface(pool.Name) is not { } image || image.Index != Index)
                return false;
            Image = image;
            return true;
        }
        if (Slot is not { } slot || bridge.TakeBuffer(slot.Requested) is not { } bytes)
            return false;
        if (slot.Capacity is not null)
        {
            (First, (Rows, Bytes)) = (0, SpineRows.Unpack(slot, bytes));
            return true;
        }
        if (slot.Kind is null)
        {
            Bytes = bytes;
            return true;
        }
        if (SpineKindRows.Read(bytes, _number, slot.Stride) is not { } window)
            return _waiting = false;
        (First, Rows, Bytes) = (window.First, window.Total, window.Rows);
        return true;
    }
}
