// xanadu.input: what the mouse and keyboard are doing, for stacks that answer them. Written once a frame by the host
// (HostCore/Input/HostShaderInput.cs). Places are target pixels, the space draws put corners in.
//
//     [Size(1)] List<uint> count;
//
//     [Pass(1, groups: 1)]
//     void think(uint i)
//     {
//         Rect button = Rect(100, 100, 300, 160);
//         if (cursor.pressed(buttons.left) && cursor.pressedOn(button))
//             count[0] += 1;
//     }
//
// `held` is down now, `pressed` and `released` are this frame's edges: a click shorter than a frame shows both.
module input;

/// One frame of input, as the host writes it.
/// @hidden
public struct InputFrame
{
    public float2 at;
    public float2 pressedAt;
    public float2 wheel;        // notches this frame, notches since start
    public uint buttons;        // held, pressed << 8, released << 16
    public uint modifiers;
    public uint2 keysHeld;
    public uint2 keysPressed;
};

/// @hidden
[Global] public StructuredBuffer<InputFrame> inputFrame;

/// The mouse buttons.
public namespace buttons
{
    public static const uint left = 1, right = 2, middle = 4;
}

/// A box by its corners, in target pixels.
public struct Rect
{
    public float2 topLeft;
    public float2 bottomRight;

    public __init() { topLeft = 0; bottomRight = 0; }
    public __init(float2 topLeft, float2 bottomRight) { this.topLeft = topLeft; this.bottomRight = bottomRight; }
    public __init(float left, float top, float right, float bottom) { topLeft = float2(left, top); bottomRight = float2(right, bottom); }

    public property float2 size { get { return bottomRight - topLeft; } }
    public property float2 centre { get { return (topLeft + bottomRight) * 0.5; } }

    public bool holds(float2 p) => all(p >= topLeft) && all(p < bottomRight);

    /// Where `p` is across it: (0, 0) its top left, (1, 1) its bottom right, past those outside it.
    public float2 fraction(float2 p) => (p - topLeft) / max(size, float2(1e-6));
}

/// The pointer.
public struct Cursor
{
    public property float2 at { get { return inputFrame[0].at; } }
    /// Where the last press of any button went down.
    public property float2 pressedAt { get { return inputFrame[0].pressedAt; } }
    /// Wheel notches this frame; positive is up.
    public property float wheel { get { return inputFrame[0].wheel.x; } }

    public bool held(uint button) => (inputFrame[0].buttons & button) != 0;
    public bool pressed(uint button) => (inputFrame[0].buttons & (button << 8)) != 0;
    public bool released(uint button) => (inputFrame[0].buttons & (button << 16)) != 0;

    public bool within(Rect r) => r.holds(at);
    /// Whether the last press went down in `r`: a drag that began there keeps it while held.
    public bool pressedOn(Rect r) => r.holds(pressedAt);
}

public static const Cursor cursor = Cursor();

/// A key on the keyboard: the letters, the digits and the named ones.
public enum KeyCode : uint
{
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    Left, Right, Up, Down, Space, Enter, Escape, Tab, Backspace, Delete, Home, End, PageUp, PageDown,
}

public struct Keyboard
{
    public bool held(KeyCode key) => bit(inputFrame[0].keysHeld, uint(key));
    public bool pressed(KeyCode key) => bit(inputFrame[0].keysPressed, uint(key));

    public property bool shift { get { return (inputFrame[0].modifiers & 1) != 0; } }
    public property bool ctrl { get { return (inputFrame[0].modifiers & 2) != 0; } }
    public property bool alt { get { return (inputFrame[0].modifiers & 4) != 0; } }

    static bool bit(uint2 words, uint k) => (words[k >> 5] & (1u << (k & 31))) != 0;
}

public static const Keyboard keyboard = Keyboard();
