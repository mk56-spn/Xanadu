using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The game's world listed for the IDE's WORLD tree (<see cref="SpineWorldList"/>): while something is
/// <see cref="Wanted"/>, the world is asked for that page in one frame when it is another than the last (a scroll, a fold,
/// the filter), else every quarter of a second it runs, and the frame's answer, copied back for that frame only,
/// is the new <see cref="Listing"/>. Nothing is sent, run or copied between, nor while nothing is wanted. One ask is out
/// at a time. A world held still runs its frame again for a new page (<see cref="Asks"/>), never for a refresh.
/// </summary>
internal sealed class SpineListings
{
    private const long RefreshMs = 250, LostMs = 1000;
    private static readonly InboxId<uint> AskInbox = new(SpineWorldList.Ask);

    private uint _number;
    private long _askedAt;
    private bool _waiting;
    private WorldWant? _asked;
    private uint _askedReveal;

    /// <summary>What to list; null while the WORLD tree doesn't show.</summary>
    public WorldWant? Wanted { get; set; }

    /// <summary>The entity (id + 1) whose page is wanted, its parents open; 0 for none.</summary>
    public uint Reveal { get; set; }

    /// <summary>The newest listing; null until one came, and after the world's plan changed.</summary>
    public SpineListing? Listing { get; private set; }

    /// <summary>The archetypes listed with it; null while the table doesn't show.</summary>
    public List<SpineArchetypeListed>? Archetypes { get; private set; }

    /// <summary>What <see cref="Listing"/> answers.</summary>
    public WorldWant? Answers { get; private set; }

    /// <summary>Moves on with each new <see cref="Listing"/>.</summary>
    public uint Version { get; private set; }

    /// <summary>Whether a world held still has to run its frame again to be asked what is wanted.</summary>
    public bool Asks => Wanted is not null && (_waiting ? Environment.TickCount64 - _askedAt > LostMs : Listing is null || Other);

    /// <summary>Whether what is wanted is another page than was asked last (the selection alone waits for a refresh).</summary>
    private bool Other => Wanted is { } w && (_asked is not { } a || Reveal != _askedReveal || w with { Selected = 0 } != a with { Selected = 0 });

    /// <summary>The plan changed: what was listed is of the old world.</summary>
    public void Forget() => (Listing, Archetypes, Answers, _asked, _waiting, Version) = (null, null, null, null, false, Version + 1);

    /// <summary>Before a frame of the world: asks it for a listing when one is due.</summary>
    public void Send(IGpuBridge bridge, SpinePlan plan)
    {
        if (Wanted is not { } want || !SpineWorldList.In(plan))
            return;
        // A listing that never came (a world stopped, a frame cut short) is asked again a second on.
        long since = Environment.TickCount64 - _askedAt;
        if (_waiting ? since < LostMs : !Other && since < RefreshMs)
            return;
        _number = _number + 1 == 0 ? 1 : _number + 1;
        uint[] words = SpineWorldList.Words(plan, new SpineWorldAsk(_number, want.First, want.Open, want.Filter, want.Archetype, want.Selected, Reveal, want.Table));
        words.CopyTo(bridge.WriteInbox(AskInbox, words.Length));
        bridge.AskBuffer(SpineWorldList.Page);
        if (want.Table)
            bridge.AskBuffer(SpineWorldList.Archetypes);
        (_asked, _askedReveal, _askedAt, _waiting) = (want, Reveal, Environment.TickCount64, true);
    }

    /// <summary>Each host frame: takes in the listing once the frame that was asked has come back.</summary>
    public void Read(IGpuBridge bridge, SpinePlan plan)
    {
        if (!_waiting || bridge.TakeBuffer(SpineWorldList.Page) is not { } page
            || SpineWorldList.Read(plan, MemoryMarshal.Cast<byte, uint>(page), _number) is not { } listing)
            return;
        Archetypes = bridge.TakeBuffer(SpineWorldList.Archetypes) is { } table
            ? SpineWorldList.ReadArchetypes(plan, MemoryMarshal.Cast<byte, uint>(table), listing.Archetypes) : null;
        (Listing, Answers, _waiting, Version) = (listing, _asked, false, Version + 1);
    }
}
