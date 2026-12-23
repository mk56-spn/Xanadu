module engine.input;

// Player input, updated before Frame. The singletons Keys, Pointer and Pad hold what is held, pressed and released this
// frame. Each press also emits a KeyPress event with its age, so a game can judge it at the time it happened instead of at
// the start of the frame (engine.sound's musicPositionAt converts the age to a song time). The host sends the raw state
// (Spine/SpineInput.cs).

/// A key, pointer button or pad button was pressed, `secondsAgo` before this frame. Events are in the order of the presses.
/// `code` is an SDL scancode (KeyA…), PressPointer + 0 left, 1 middle, 2 right, or PressPad + a Pad… code.
public event KeyPress {
    uint code;
    float secondsAgo;
}

/// Keyboard state, one bit per scancode (0..127, then 128..255 in the High fields). `repeated` is the key that repeats this
/// frame because it is held; 0 is none.
public singleton Keys {
    uint4 held; uint4 heldHigh;
    uint4 pressed; uint4 pressedHigh;
    uint4 released; uint4 releasedHigh;
    uint repeated;
    uint repeating;
    float repeatIn;
}

/// Pointer position on the target in pixels, its movement since the last frame, its buttons (1 left, 2 right, 4 middle) and
/// the wheel steps this frame.
public singleton Pointer {
    float2 position;
    float2 moved;
    uint held; uint pressed; uint released;
    int wheel;
}

/// All gamepads combined: buttons (one bit per Pad… code), the left and right sticks (left x, y, right x, y; -1..1, y down,
/// dead zone applied; the pad with the largest deflection is used), the triggers (0..1) and how many pads are connected.
public singleton Pad {
    uint held; uint pressed; uint released;
    uint plugged;
    float4 sticks;
    float2 triggers;
}

struct InputPointer { float2 position; uint held; int wheel; };
struct InputGamepad { float4 sticks; float2 triggers; uint held; uint slot; };
struct InputPress { uint code; float secondsAgo; };

inbox uint inputKeys[8];
inbox InputPointer inputPointer[1];
inbox InputGamepad inputGamepads[4];
inbox InputPress inputPresses[64];

/// Seconds before a held key starts to repeat, and between repeats.
const float KeyRepeatDelay = 0.42;
const float KeyRepeatInterval = 1.0 / 30;

/// Stick deflection below this is ignored. Above it, the output is rescaled to start at 0.
const float PadDeadZone = 0.2;

void BeforeFrame()
{
    uint4 now = uint4(0, 0, 0, 0), nowHigh = uint4(0, 0, 0, 0);
    if (inputKeys.count >= 8) {
        now = uint4(inputKeys[0], inputKeys[1], inputKeys[2], inputKeys[3]);
        nowHigh = uint4(inputKeys[4], inputKeys[5], inputKeys[6], inputKeys[7]);
    }
    Keys.pressed = now & ~Keys.held;
    Keys.pressedHigh = nowHigh & ~Keys.heldHigh;
    Keys.released = Keys.held & ~now;
    Keys.releasedHigh = Keys.heldHigh & ~nowHigh;
    Keys.held = now;
    Keys.heldHigh = nowHigh;

    // The last key pressed repeats while it is held. Pressing a modifier doesn't change which key repeats.
    uint fresh = firstKey(Keys.pressed, Keys.pressedHigh);
    Keys.repeated = 0;
    if (fresh != 0 && fresh < KeyLeftCtrl) {
        Keys.repeating = fresh;
        Keys.repeatIn = KeyRepeatDelay;
    } else if (Keys.repeating != 0 && !keyBit(now, nowHigh, Keys.repeating)) {
        Keys.repeating = 0;
    } else if (Keys.repeating != 0) {
        Keys.repeatIn -= dt;
        if (Keys.repeatIn <= 0) {
            Keys.repeated = Keys.repeating;
            Keys.repeatIn = max(Keys.repeatIn + KeyRepeatInterval, 0);
        }
    }

    InputPointer sent = { Pointer.position, 0, 0 };
    if (inputPointer.count > 0) sent = inputPointer[0];
    Pointer.moved = sent.position - Pointer.position;
    Pointer.position = sent.position;
    Pointer.pressed = sent.held & ~Pointer.held;
    Pointer.released = Pointer.held & ~sent.held;
    Pointer.held = sent.held;
    Pointer.wheel = sent.wheel;

    uint held = 0;
    float2 left = float2(0, 0), right = float2(0, 0), triggers = float2(0, 0);
    uint plugged = min(inputGamepads.count, 4);
    for (uint i = 0; i < plugged; i++) {
        InputGamepad row = inputGamepads[i];
        held |= row.held;
        float2 l = applyDeadZone(row.sticks.xy), r = applyDeadZone(row.sticks.zw);
        if (length(l) > length(left)) left = l;
        if (length(r) > length(right)) right = r;
        triggers = max(triggers, saturate(row.triggers));
    }
    Pad.pressed = held & ~Pad.held;
    Pad.released = Pad.held & ~held;
    Pad.held = held;
    Pad.plugged = plugged;
    Pad.sticks = float4(left, right);
    Pad.triggers = triggers;

    for (uint i = 0; i < min(inputPresses.count, 64); i++)
        cmd.Emit(KeyPress(inputPresses[i].code, inputPresses[i].secondsAgo));
}

/// Stick input with the dead zone removed and rescaled to 0..1.
float2 applyDeadZone(float2 s)
{
    float l = length(s);
    if (l <= PadDeadZone) return float2(0, 0);
    return s / l * min(1, (l - PadDeadZone) / (1 - PadDeadZone));
}

bool keyBit(uint4 low, uint4 high, uint code)
{
    if (code >= 256) return false;
    uint4 words = code < 128 ? low : high;
    return (words[(code >> 5) & 3] & (1 << (code & 31))) != 0;
}

uint firstKey(uint4 low, uint4 high)
{
    for (uint w = 0; w < 8; w++) {
        uint bits = w < 4 ? low[w] : high[w - 4];
        if (bits != 0) return w * 32 + firstbitlow(bits);
    }
    return 0;
}

public bool keyHeld(uint code) { return keyBit(Keys.held, Keys.heldHigh, code); }
public bool keyPressed(uint code) { return keyBit(Keys.pressed, Keys.pressedHigh, code); }
public bool keyReleased(uint code) { return keyBit(Keys.released, Keys.releasedHigh, code); }
/// Pressed this frame, or repeating because it is held. Use it for typing and list navigation.
public bool keyTyped(uint code) { return keyPressed(code) || (code != 0 && Keys.repeated == code); }
public bool padHeld(uint code) { return (Pad.held & (1 << code)) != 0; }
public bool padPressed(uint code) { return (Pad.pressed & (1 << code)) != 0; }

/// Offsets of KeyPress.code for pointer buttons and pad buttons.
public const uint PressPointer = 512;
public const uint PressPad = 1024;

// SDL scancodes.
public const uint KeyA = 4, KeyB = 5, KeyC = 6, KeyD = 7, KeyE = 8, KeyF = 9, KeyG = 10, KeyH = 11, KeyI = 12, KeyJ = 13;
public const uint KeyK = 14, KeyL = 15, KeyM = 16, KeyN = 17, KeyO = 18, KeyP = 19, KeyQ = 20, KeyR = 21, KeyS = 22, KeyT = 23;
public const uint KeyU = 24, KeyV = 25, KeyW = 26, KeyX = 27, KeyY = 28, KeyZ = 29;
public const uint Key1 = 30, Key2 = 31, Key3 = 32, Key4 = 33, Key5 = 34, Key6 = 35, Key7 = 36, Key8 = 37, Key9 = 38, Key0 = 39;
public const uint KeyReturn = 40;
public const uint KeyEscape = 41;
public const uint KeyBackspace = 42;
public const uint KeyTab = 43;
public const uint KeySpace = 44;
public const uint KeyF1 = 58, KeyF2 = 59, KeyF3 = 60, KeyF4 = 61, KeyF5 = 62, KeyF6 = 63;
public const uint KeyF7 = 64, KeyF8 = 65, KeyF9 = 66, KeyF10 = 67, KeyF11 = 68, KeyF12 = 69;
public const uint KeyHome = 74;
public const uint KeyPageUp = 75;
public const uint KeyDelete = 76;
public const uint KeyEnd = 77;
public const uint KeyPageDown = 78;
public const uint KeyRight = 79;
public const uint KeyLeft = 80;
public const uint KeyDown = 81;
public const uint KeyUp = 82;
public const uint KeyPadEnter = 88;
public const uint KeyLeftCtrl = 224;
public const uint KeyLeftShift = 225;
public const uint KeyLeftAlt = 226;
public const uint KeyRightCtrl = 228;
public const uint KeyRightShift = 229;
public const uint KeyRightAlt = 230;

// Pad buttons, in SDL's numbering.
public const uint PadSouth = 0;
public const uint PadEast = 1;
public const uint PadWest = 2;
public const uint PadNorth = 3;
public const uint PadBack = 4;
public const uint PadStart = 6;
public const uint PadLeftShoulder = 9;
public const uint PadRightShoulder = 10;
public const uint PadUp = 11;
public const uint PadDown = 12;
public const uint PadLeft = 13;
public const uint PadRight = 14;
