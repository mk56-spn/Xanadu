using System.Diagnostics;
using System.Numerics;
using MoonWorks.Input;
using Xanadu.GpuBridge;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>
/// The player's input on its way to a <see cref="SpineStage"/>'s world: what is held and typed as the host last read it, and
/// what was pressed, let go and moved since the world's last frame, each at its own time. A frame's input and its music are of
/// one moment, when that input was read: the world knows all that was done up to where it is told the song is.
/// </summary>
internal sealed class StageInput
{
    private readonly SpineTyping _typing = new();
    private readonly SpineInputLog _log = new();
    private long _readAt = Stopwatch.GetTimestamp();

    /// <summary>What is held and typed.</summary>
    private SpineInputFrame _held = new(new uint[8], default, [], [], [], default, []);

    /// <summary>
    /// Takes in what the host just read. The pointer is at <paramref name="pointer"/> on the world's target, on which a pixel of
    /// the host's frame is <paramref name="scale"/>. A world <paramref name="held"/> hears nothing of what waited until now.
    /// </summary>
    public void Read(Inputs inputs, IGpuBridge bridge, Vector2 pointer, Vector2 scale, bool keys, bool buttons, bool held)
    {
        Mouse mouse = inputs.Mouse;
        if (held)
            _log.Drop();
        _log.Take(inputs.Events, inputs.ReadAt, place => pointer + (place - mouse.Position) * mouse.Scale * scale, keys, buttons);
        _readAt = inputs.ReadAt;
        _held = SpineInput.Read(inputs, pointer, keys, buttons) with { Text = _typing.Take(bridge, keys) };
    }

    /// <summary>What the next frame is told, <paramref name="dt"/> after the last. What was done and typed goes to one frame only.</summary>
    public SpineInputFrame Give(SpineSounds sounds, float dt)
    {
        SpineMusicRow music = sounds.Now(_readAt, dt);
        (SpineButtonRow[] buttons, SpineMoveRow[] moves) = _log.Give(_readAt, sounds.At);
        SpineInputFrame given = _held with { Buttons = buttons, Moves = moves, Music = music };
        _held = _held with { Text = [] };
        return given;
    }

    public void Stop() => _typing.Stop();
}
