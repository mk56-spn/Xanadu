using Xanadu.Ui.Systems.Input;

namespace Xanadu.Tests.VisualTests;

/// <summary>Deterministic pointer source used by scene tests; its wheel too, as the host's pointer is.</summary>
public sealed class ScriptedPointerInputSource : IBlockingPointerInputSource, IWheelSource
{
    public Vector2 Position;

    public bool Pressed;

    public bool Blocked { get; private set; }

    public void Reset()
    {
        Position = Vector2.Zero;
        Pressed = false;
        Blocked = false;
    }

    public void SetBlocked(bool blocked) => Blocked = blocked;

    public void Click(Vector2 position)
    {
        Position = position;
        Pressed = true;
    }

    public void Release() => Pressed = false;

    public PointerInput Read() => new(Position, Pressed && !Blocked);

    /// <summary>Wheel notches a step has turned, not taken yet.</summary>
    public int Notches { get; set; }

    public bool Control => false;

    public bool Shift => false;

    public int TakeWheel()
    {
        int notches = Notches;
        Notches = 0;
        return notches;
    }
}
