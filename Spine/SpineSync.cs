using System;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// The barriers between a frame's Spine dispatches, one only where a dispatch reads a slot written since the last or
/// writes one read or written since (<see cref="SpineAccess"/>). The device layer's own barrier before every dispatch
/// is off while the steps record (<see cref="Begin"/> to <see cref="End"/>): it was most of the steps' GPU time, and
/// most steps follow one they share nothing with.
/// </summary>
internal sealed class SpineSync(int bdaSlotCount)
{
    private readonly bool[] _read = new bool[bdaSlotCount + 1], _written = new bool[bdaSlotCount + 1];

    /// <summary>A dispatch that may touch anything ran (playback, the batched args): the next one waits for it.</summary>
    private bool _all;

    /// <summary>No barrier since <see cref="Begin"/>.</summary>
    private bool _first;

    /// <summary>Turns the layer's barriers off; the first dispatch waits for everything before.</summary>
    public void Begin(CommandBuffer cmd)
    {
        DeviceLayer.AutoSync(cmd, false);
        _all = _first = true;
    }

    /// <summary>Turns the layer's barriers back on, for what records after the steps.</summary>
    public void End(CommandBuffer cmd) => DeviceLayer.AutoSync(cmd, true);

    /// <summary>Before a dispatch of <paramref name="access"/>; <paramref name="indirect"/> reads its groups from the args.</summary>
    public void Before(CommandBuffer cmd, SpineAccess access, bool indirect = false)
    {
        bool wait = _all || access.Any || indirect && _written[SpinePlan.ArgsSlot];
        foreach (int s in access.Reads)
            wait |= _written[s];
        foreach (int s in access.Writes)
            wait |= _written[s] || _read[s];
        if (wait)
            Barrier(cmd, full: _first);
        foreach (int s in access.Reads)
            _read[s] = true;
        foreach (int s in access.Writes)
            _written[s] = true;
        if (indirect)
            _read[SpinePlan.ArgsSlot] = true;
        _all |= access.Any;
    }

    /// <summary>Before a dispatch that may touch anything: it waits for all before it, and all after wait for it.</summary>
    public void BeforeAll(CommandBuffer cmd)
    {
        Barrier(cmd, full: _first);
        _all = true;
    }

    private void Barrier(CommandBuffer cmd, bool full = false)
    {
        // Only the first waits on what came before the steps (uploads, copies, draws); after it, only dispatches ran.
        if (full)
            DeviceLayer.Barrier(cmd);
        else
            DeviceLayer.ComputeBarrier(cmd);
        _first = false;
        Array.Clear(_read);
        Array.Clear(_written);
        _all = false;
    }
}
