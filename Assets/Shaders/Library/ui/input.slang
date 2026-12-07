// ui.input: what the mouse and keyboard are doing, for stacks that answer them. Written once a frame by the host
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
//
// A game that looks around with the mouse takes it (mouse capture): the pointer hides and stays put, and
// `cursor.moved` says how far the mouse went each frame, as far as it goes. Declare a hold and take it or let go in a pass:
//
//     [Reported] Stored<PointerHold> hold;
//
//         if (cursor.pressed(buttons.left)) hold.take();
//         if (keyboard.pressed(KeyCode.Escape)) hold.release();
//         yaw += cursor.moved.x * 0.003;
//
// The host lets go by itself on Escape, until the game takes it again, and when the stack stops running.
module input;
import xanadu.stage;
import ui.rect;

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
    public float2 moved;        // the mouse's motion this frame, held or not
    public uint captured;
    public uint unused;
};

/// @hidden
[Global] public StructuredBuffer<InputFrame> inputFrame;

/// The mouse buttons.
public namespace buttons
{
    public static const uint left = 1, right = 2, middle = 4;
}

/// The pointer.
public struct Cursor
{
    public property float2 at { get { return inputFrame[0].at; } }
    /// Where the last press of any button went down.
    public property float2 pressedAt { get { return inputFrame[0].pressedAt; } }
    /// Wheel notches this frame; positive is up.
    public property float wheel { get { return inputFrame[0].wheel.x; } }

    /// How far the mouse moved this frame, in target pixels: the way to look around while it is held (see PointerHold).
    public property float2 moved { get { return inputFrame[0].moved; } }
    /// Whether a stack holds the mouse: hidden, kept still, only `moved` changing.
    public property bool captured { get { return inputFrame[0].captured != 0; } }

    public bool held(uint button) => (inputFrame[0].buttons & button) != 0;
    public bool pressed(uint button) => (inputFrame[0].buttons & (button << 8)) != 0;
    public bool released(uint button) => (inputFrame[0].buttons & (button << 16)) != 0;

    public bool over(Rect r) => r.holds(at);
    /// Whether the last press went down in `r`: a drag that began there keeps it while held.
    public bool pressedOn(Rect r) => r.holds(pressedAt);
}

public static const Cursor cursor = Cursor();

/// A stack's ask to hold the mouse: `[Reported] Stored<PointerHold> hold;`, then `hold.take()` and `hold.release()` in a
/// pass. The host reads it a frame or two late and takes or lets go of the mouse.
public struct PointerHold
{
    public uint held;
    /// Counts the takes: after the host lets go on Escape, it holds again only for a new take.
    public uint takes;

    [mutating] public void take()
    {
        if (held == 0 || !cursor.captured)
            takes += 1;
        held = 1;
    }

    [mutating] public void release() => held = 0;
}

/// A key on the keyboard: the letters, the digits and the named ones.
public enum KeyCode : uint
{
    A,
    B,
    C,
    D,
    E,
    F,
    G,
    H,
    I,
    J,
    K,
    L,
    M,
    N,
    O,
    P,
    Q,
    R,
    S,
    T,
    U,
    V,
    W,
    X,
    Y,
    Z,
    D0,
    D1,
    D2,
    D3,
    D4,
    D5,
    D6,
    D7,
    D8,
    D9,
    Left,
    Right,
    Up,
    Down,
    Space,
    Enter,
    Escape,
    Tab,
    Backspace,
    Delete,
    Home,
    End,
    PageUp,
    PageDown,
}

public struct Keyboard
{
    public bool held(KeyCode key) => bit(inputFrame[0].keysHeld, uint(key));
    public bool pressed(KeyCode key) => bit(inputFrame[0].keysPressed, uint(key));
    /// +1 while `positive` is held, -1 while `negative` is held, 0 while neither or both are.
    public float axis(KeyCode positive, KeyCode negative) => (held(positive) ? 1.0 : 0.0) - (held(negative) ? 1.0 : 0.0);

    public property bool shift { get { return (inputFrame[0].modifiers & 1) != 0; } }
    public property bool ctrl { get { return (inputFrame[0].modifiers & 2) != 0; } }
    public property bool alt { get { return (inputFrame[0].modifiers & 4) != 0; } }

    static bool bit(uint2 words, uint k) => (words[k >> 5] & (1u << (k & 31))) != 0;
}

public static const Keyboard keyboard = Keyboard();
