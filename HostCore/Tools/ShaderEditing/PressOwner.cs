using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Whether the pointer is a node's: while the button is up, wherever it reaches the node; while it is down, wherever it goes if the
/// press began there. So a drag that starts on the node stays its own, and one that starts elsewhere (on the game, docked or filling
/// the window) never gets to it.
/// </summary>
internal struct PressOwner
{
    private bool _down, _has;

    /// <summary>Once a frame: <paramref name="at"/> is the node's pointer, and <paramref name="reaches"/> whether it gets to the node now.</summary>
    public bool Follow(PointerAt at, bool reaches)
    {
        if (!at.Held || !_down)
            _has = reaches;
        _down = at.Held;
        return _has;
    }
}
