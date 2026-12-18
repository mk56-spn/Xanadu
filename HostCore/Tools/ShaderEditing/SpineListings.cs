using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The game's world listed for the IDE's WORLD tree (<see cref="SpineWorldList"/>), as <see cref="SpineInspection"/>
/// reads the pick back: while <see cref="Wanted"/>, every <see cref="Refresh"/> seconds the world is asked (its
/// <see cref="SpineWorldList.Ask"/> set to a new number for one frame) and the frame's answer, once it comes back, is the
/// new <see cref="Listing"/>. A world held still runs its frame again for it (<see cref="Asks"/>).
/// </summary>
internal sealed class SpineListings
{
    private const float Refresh = 0.25f;
    private static readonly OutboxId<uint> RowsOutbox = new(SpineWorldList.Rows);

    private uint _number, _sent;
    private long _sentRun = long.MaxValue;
    private bool _waiting;
    private float _next;

    /// <summary>Whether the WORLD tree shows, so the world is to be listed.</summary>
    public bool Wanted { get; set; }

    /// <summary>The newest listing; null until one came, and after the world's plan changed.</summary>
    public SpineListing? Listing { get; private set; }

    /// <summary>Moves on with each new <see cref="Listing"/>.</summary>
    public uint Version { get; private set; }

    /// <summary>Whether the world has been asked and hasn't answered: a world held still has to run its frame again for it.</summary>
    public bool Asks => _waiting;

    /// <summary>The plan changed: what was listed is of the old world.</summary>
    public void Forget() => (Listing, _waiting, _next, Version) = (null, false, 0f, Version + 1);

    /// <summary>Before frame <paramref name="run"/>: asks for a listing when one is due, and stops asking the frame after.</summary>
    public void Send(IGpuBridge bridge, SpinePlan plan, long run)
    {
        if (!SpineWorldList.In(plan))
            return;
        float now = Environment.TickCount64 / 1000f;
        uint ask = 0;
        // A listing that never came (a world stopped, a frame thrown away) is asked again a second on.
        if (Wanted && now >= _next + (_waiting ? 1f : 0f))
        {
            (ask, _waiting, _next, _sentRun) = (++_number == 0 ? ++_number : _number, true, now + Refresh, run);
            bridge.ReadOutbox(RowsOutbox);
        }
        if (ask != _sent)
            bridge.SetScalar(SpineWorldList.Ask, in ask);
        _sent = ask;
    }

    /// <summary>Each host frame: takes in the listing once the frame that was asked has come back.</summary>
    public void Read(IGpuBridge bridge, SpinePlan plan)
    {
        if (!_waiting || bridge.OutboxFrame < _sentRun || !SpineWorldList.In(plan))
            return;
        if (SpineWorldList.Read(plan, bridge.ReadOutbox(RowsOutbox), _number) is { } listing)
            (Listing, _waiting, Version) = (listing, false, Version + 1);
    }
}
