module engine.input;

// The player's input, ready before Frame: what is held, pressed and let go this frame, in the singletons Keys, Pointer and
// Pad; and a KeyPress event for each press, with how long ago it was, so a game can judge it when it happened rather than in
// the frame it landed in (engine.sound's heardAt puts it on the song's clock). The host sends the raw state
// (Spine/SpineInput.cs).

/// A key (its SDL scancode: KeyA…), a pointer button (PressPointer + 0 left, 1 middle, 2 right) or a pad's button (PressPad +
/// PadSouth…) going down, `ago` seconds before this frame. In the order they happened.
public event KeyPress {
    uint code;
    float ago;
}

/// Every key, a bit a scancode (0..127, then 128..255): held now, pressed this frame, let go this frame; and the key that
/// types again this frame because it is held (0: none).
public singleton Keys {
    uint4 held; uint4 heldHigh;
    uint4 pressed; uint4 pressedHigh;
    uint4 released; uint4 releasedHigh;
    uint repeated;
    uint repeating;
    float repeatIn;
}

/// The pointer on the target (pixels), how far it moved since the frame before, its buttons (1 left, 2 right, 4 middle)
/// and the wheel's turn this frame.
public singleton Pointer {
    float2 at;
    float2 moved;
    uint held; uint pressed; uint released;
    int wheel;
}

/// Every pad as one: buttons (a bit a PadSouth… code), the furthest pushed stick of each side (left x, y, right x, y;
/// -1..1, y down, past the dead zone), the triggers (0..1) and how many are plugged in.
public singleton Pad {
    uint held; uint pressed; uint released;
    uint plugged;
    float4 sticks;
    float2 triggers;
}

struct InputPointer { float2 at; uint held; int wheel; };
struct InputGamepad { float4 sticks; float2 triggers; uint held; uint slot; };
struct InputPress { uint code; float ago; };

inbox uint inputKeys[8];
inbox InputPointer inputPointer[1];
inbox InputGamepad inputGamepads[4];
inbox InputPress inputPresses[64];

/// Seconds a held key waits before it types again, and between one and the next.
const float KeyRepeatDelay = 0.42;
const float KeyRepeatEvery = 1.0 / 30;

/// How far a stick must go before it counts; past it the push grows from 0 again.
const float PadDeadZone = 0.2;

void BeforeFrame() { ReadInput(); }

void ReadInput(Keys k, Pointer p, Pad pad)
{
    uint4 now = uint4(0, 0, 0, 0), nowHigh = uint4(0, 0, 0, 0);
    if (inputKeys.count >= 8) {
        now = uint4(inputKeys[0], inputKeys[1], inputKeys[2], inputKeys[3]);
        nowHigh = uint4(inputKeys[4], inputKeys[5], inputKeys[6], inputKeys[7]);
    }
    k.pressed = now & ~k.held;
    k.pressedHigh = nowHigh & ~k.heldHigh;
    k.released = k.held & ~now;
    k.releasedHigh = k.heldHigh & ~nowHigh;
    k.held = now;
    k.heldHigh = nowHigh;

    // The last key pressed types again while it is held; a modifier pressed over it doesn't take its place.
    uint fresh = lowestKey(k.pressed, k.pressedHigh);
    k.repeated = 0;
    if (fresh != 0 && fresh < KeyLeftCtrl) {
        k.repeating = fresh;
        k.repeatIn = KeyRepeatDelay;
    } else if (k.repeating != 0 && !keyBit(now, nowHigh, k.repeating)) {
        k.repeating = 0;
    } else if (k.repeating != 0) {
        k.repeatIn -= dt;
        if (k.repeatIn <= 0) {
            k.repeated = k.repeating;
            k.repeatIn = max(k.repeatIn + KeyRepeatEvery, 0);
        }
    }

    InputPointer sent = { p.at, 0, 0 };
    if (inputPointer.count > 0) sent = inputPointer[0];
    p.moved = sent.at - p.at;
    p.at = sent.at;
    p.pressed = sent.held & ~p.held;
    p.released = p.held & ~sent.held;
    p.held = sent.held;
    p.wheel = sent.wheel;

    uint held = 0;
    float2 left = float2(0, 0), right = float2(0, 0), triggers = float2(0, 0);
    uint plugged = min(inputGamepads.count, 4);
    for (uint i = 0; i < plugged; i++) {
        InputGamepad row = inputGamepads[i];
        held |= row.held;
        float2 l = pastDeadZone(row.sticks.xy), r = pastDeadZone(row.sticks.zw);
        if (length(l) > length(left)) left = l;
        if (length(r) > length(right)) right = r;
        triggers = max(triggers, saturate(row.triggers));
    }
    pad.pressed = held & ~pad.held;
    pad.released = pad.held & ~held;
    pad.held = held;
    pad.plugged = plugged;
    pad.sticks = float4(left, right);
    pad.triggers = triggers;

    for (uint i = 0; i < min(inputPresses.count, 64); i++)
        cmd.Emit(KeyPress(inputPresses[i].code, inputPresses[i].ago));
}

/// A stick past its dead zone, the push grown from 0 at its edge, never longer than 1.
float2 pastDeadZone(float2 s)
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

uint lowestKey(uint4 low, uint4 high)
{
    for (uint w = 0; w < 8; w++) {
        uint bits = w < 4 ? low[w] : high[w - 4];
        if (bits != 0) return w * 32 + firstbitlow(bits);
    }
    return 0;
}

public bool keyHeld(Keys k, uint code) { return keyBit(k.held, k.heldHigh, code); }
public bool keyPressed(Keys k, uint code) { return keyBit(k.pressed, k.pressedHigh, code); }
public bool keyReleased(Keys k, uint code) { return keyBit(k.released, k.releasedHigh, code); }
/// Pressed this frame, or held long enough to type again: what typing and moving through a list listen for.
public bool keyTyped(Keys k, uint code) { return keyPressed(k, code) || (code != 0 && k.repeated == code); }
public bool padHeld(Pad p, uint code) { return (p.held & (1 << code)) != 0; }
public bool padPressed(Pad p, uint code) { return (p.pressed & (1 << code)) != 0; }

/// What a KeyPress's code counts from for the pointer's buttons and a pad's.
public const uint PressPointer = 512;
public const uint PressPad = 1024;

// SDL scancodes. A letter is KeyA plus its place (KeyA + 3 is D), a digit Key1 plus one less (Key1 + 9 is 0).
public const uint KeyA = 4;
public const uint KeyD = 7;
public const uint KeyF = 9;
public const uint KeyJ = 13;
public const uint KeyK = 14;
public const uint KeyR = 21;
public const uint Key1 = 30;
public const uint KeyReturn = 40;
public const uint KeyEscape = 41;
public const uint KeyBackspace = 42;
public const uint KeyTab = 43;
public const uint KeySpace = 44;
public const uint KeyF1 = 58;
public const uint KeyHome = 74;
public const uint KeyPageUp = 75;
public const uint KeyDelete = 76;
public const uint KeyEnd = 77;
public const uint KeyPageDown = 78;
public const uint KeyRight = 79;
public const uint KeyLeft = 80;
public const uint KeyDown = 81;
public const uint KeyUp = 82;
public const uint KeyLeftCtrl = 224;
public const uint KeyLeftShift = 225;
public const uint KeyLeftAlt = 226;

// Pad buttons, as SDL numbers them.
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
