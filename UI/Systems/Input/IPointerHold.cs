namespace Xanadu.Ui.Systems.Input;

/// <summary>The mouse as a held pointer: its motion since last taken, and whether it is held (hidden, kept still).</summary>
public interface IPointerHold
{
    bool Captured { get; }

    /// <summary>The motion since the last call, in design pixels.</summary>
    Vector2 TakeMotion();
}
