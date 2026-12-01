using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The shape instances under the pointer a press could take, top first (<c>ShapeSites.Under</c>): a press takes the
/// top one, an Alt+press the one under whatever is selected, round to the top again, so overlapping shapes can each be
/// reached (Docs/shader-ide.md K1).
/// </summary>
internal sealed class ShapePicks
{
    private List<(int Site, int Instance)> _under = [];

    /// <summary>What a plain press takes; null with nothing under the pointer.</summary>
    public (int Site, int Instance)? Top => _under is [var first, ..] ? first : null;

    /// <summary>Takes the latest shapes under the pointer; true when they changed.</summary>
    public bool Set(List<(int Site, int Instance)> under)
    {
        if (under.SequenceEqual(_under))
            return false;
        _under = under;
        return true;
    }

    /// <summary>What an Alt+press takes: the one under <paramref name="selected"/>, else the top one.</summary>
    public (int Site, int Instance)? After((int Site, int Instance)? selected)
    {
        int at = selected is { } current ? _under.IndexOf(current) : -1;
        return at < 0 ? Top : _under[(at + 1) % _under.Count];
    }
}
