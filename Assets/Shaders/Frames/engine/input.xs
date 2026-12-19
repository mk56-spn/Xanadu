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
const float KeyRepeatEvery = 1.0 / 30.0;

/// How far a stick must go before it counts; past it the push grows from 0 again.
const float PadDeadZone = 0.2;

void BeforeFrame() { ReadInput(); }

void ReadInput(Keys k, Pointer p, Pad pad)
{
    uint4 now = uint4(0u, 0u, 0u, 0u), nowHigh = uint4(0u, 0u, 0u, 0u);
    if (inputKeys.count >= 8u) {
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
    k.repeated = 0u;
    if (fresh != 0u && fresh < KeyLeftCtrl) {
        k.repeating = fresh;
        k.repeatIn = KeyRepeatDelay;
    } else if (k.repeating != 0u && !keyBit(now, nowHigh, k.repeating)) {
        k.repeating = 0u;
    } else if (k.repeating != 0u) {
        k.repeatIn -= dt;
        if (k.repeatIn <= 0.0) {
            k.repeated = k.repeating;
            k.repeatIn = max(k.repeatIn + KeyRepeatEvery, 0.0);
        }
    }

    InputPointer sent = { p.at, 0u, 0 };
    if (inputPointer.count > 0u) sent = inputPointer[0];
    p.moved = sent.at - p.at;
    p.at = sent.at;
    p.pressed = sent.held & ~p.held;
    p.released = p.held & ~sent.held;
    p.held = sent.held;
    p.wheel = sent.wheel;

    uint held = 0u;
    float2 left = float2(0.0, 0.0), right = float2(0.0, 0.0), triggers = float2(0.0, 0.0);
    uint plugged = min(inputGamepads.count, 4u);
    for (uint i = 0u; i < plugged; i++) {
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

    for (uint i = 0u; i < min(inputPresses.count, 64u); i++)
        cmd.Emit(KeyPress(inputPresses[i].code, inputPresses[i].ago));
}

/// A stick past its dead zone, the push grown from 0 at its edge, never longer than 1.
float2 pastDeadZone(float2 s)
{
    float l = length(s);
    if (l <= PadDeadZone) return float2(0.0, 0.0);
    return s / l * min(1.0, (l - PadDeadZone) / (1.0 - PadDeadZone));
}

bool keyBit(uint4 low, uint4 high, uint code)
{
    if (code >= 256u) return false;
    uint4 words = code < 128u ? low : high;
    return (words[(code >> 5u) & 3u] & (1u << (code & 31u))) != 0u;
}

uint lowestKey(uint4 low, uint4 high)
{
    for (uint w = 0u; w < 8u; w++) {
        uint bits = w < 4u ? low[w] : high[w - 4u];
        if (bits != 0u) return w * 32u + firstbitlow(bits);
    }
    return 0u;
}

public bool keyHeld(Keys k, uint code) { return keyBit(k.held, k.heldHigh, code); }
public bool keyPressed(Keys k, uint code) { return keyBit(k.pressed, k.pressedHigh, code); }
public bool keyReleased(Keys k, uint code) { return keyBit(k.released, k.releasedHigh, code); }
/// Pressed this frame, or held long enough to type again: what typing and moving through a list listen for.
public bool keyTyped(Keys k, uint code) { return keyPressed(k, code) || (code != 0u && k.repeated == code); }
public bool padHeld(Pad p, uint code) { return (p.held & (1u << code)) != 0u; }
public bool padPressed(Pad p, uint code) { return (p.pressed & (1u << code)) != 0u; }

/// What a KeyPress's code counts from for the pointer's buttons and a pad's.
public const uint PressPointer = 512u;
public const uint PressPad = 1024u;

// SDL scancodes. A letter is KeyA plus its place (KeyA + 3 is D), a digit Key1 plus one less (Key1 + 9 is 0).
public const uint KeyA = 4u;
public const uint KeyD = 7u;
public const uint KeyF = 9u;
public const uint KeyJ = 13u;
public const uint KeyK = 14u;
public const uint KeyR = 21u;
public const uint Key1 = 30u;
public const uint KeyReturn = 40u;
public const uint KeyEscape = 41u;
public const uint KeyBackspace = 42u;
public const uint KeyTab = 43u;
public const uint KeySpace = 44u;
public const uint KeyF1 = 58u;
public const uint KeyHome = 74u;
public const uint KeyPageUp = 75u;
public const uint KeyDelete = 76u;
public const uint KeyEnd = 77u;
public const uint KeyPageDown = 78u;
public const uint KeyRight = 79u;
public const uint KeyLeft = 80u;
public const uint KeyDown = 81u;
public const uint KeyUp = 82u;
public const uint KeyLeftCtrl = 224u;
public const uint KeyLeftShift = 225u;
public const uint KeyLeftAlt = 226u;

// Pad buttons, as SDL numbers them.
public const uint PadSouth = 0u;
public const uint PadEast = 1u;
public const uint PadWest = 2u;
public const uint PadNorth = 3u;
public const uint PadBack = 4u;
public const uint PadStart = 6u;
public const uint PadLeftShoulder = 9u;
public const uint PadRightShoulder = 10u;
public const uint PadUp = 11u;
public const uint PadDown = 12u;
public const uint PadLeft = 13u;
public const uint PadRight = 14u;
