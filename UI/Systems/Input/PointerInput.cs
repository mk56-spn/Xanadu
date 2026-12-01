
namespace Xanadu.Ui.Systems.Input;

/// <summary>One pointer sample for an input system update.</summary>
public readonly record struct PointerInput(
    Vector2 Position,
    bool Pressed,
    bool Shift = false,
    bool SecondaryPressed = false,
    bool Middle = false,
    bool Ctrl = false,
    bool Alt = false);
