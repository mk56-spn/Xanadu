module engine.input;

// The player's input in the world. Each frame the host sends what is held (Spine/SpineInput.cs): a bit for every key
// by SDL scancode, and the pointer on the world's target with its buttons and wheel. input_ingest keeps it on one
// entity, the input, and works out from the frame before what was pressed and what was let go. A system reads it after
// input_ingest, from the entity input_ingest.state[0] - 1 names (0 there: no input yet), once it has<KeyBits>:
// `KeyBits k = get<KeyBits>(id)`, then keyHeld(k, KeyW), keyPressed(k, KeySpace), keyStick(k).

public const uint InputKeyWords = 8u;   // 256 scancodes: every key but media and keypad extras

/// The pointer as sent: where on the target (pixels), the buttons held (1 left, 2 right, 4 middle), the wheel's turn.
public struct InputPointer {
    float2 at;
    uint held;
    int wheel;
};

inbox uint inputKeys[8];
inbox InputPointer inputPointer[1];

/// Every key, a bit a scancode (0..127 in the first of each pair, 128..255 in the second): held now, pressed this
/// frame, let go this frame. Fields, not arrays: a component is sized with sizeof, which takes no array.
public component KeyBits {
    uint4 held;
    uint4 heldHigh;
    uint4 pressed;
    uint4 pressedHigh;
    uint4 released;
    uint4 releasedHigh;
}

/// The pointer on the target (pixels), how far it moved since the frame before, its buttons held, pressed and let go
/// this frame (1 left, 2 right, 4 middle), and the wheel's turn this frame.
public component Pointer {
    float2 at;
    float2 moved;
    uint held;
    uint pressed;
    uint released;
    int wheel;
}

// SDL scancodes for the keys games use most.
public const uint KeyA = 4u;
public const uint KeyB = 5u;
public const uint KeyC = 6u;
public const uint KeyD = 7u;
public const uint KeyE = 8u;
public const uint KeyF = 9u;
public const uint KeyQ = 20u;
public const uint KeyR = 21u;
public const uint KeyS = 22u;
public const uint KeyW = 26u;
public const uint KeyX = 27u;
public const uint KeyZ = 29u;
public const uint Key1 = 30u;   // 1..9 then 0 follow on: Key1 + 8 is 9, Key1 + 9 is 0
public const uint KeyReturn = 40u;
public const uint KeyEscape = 41u;
public const uint KeyTab = 43u;
public const uint KeySpace = 44u;
public const uint KeyRight = 79u;
public const uint KeyLeft = 80u;
public const uint KeyDown = 81u;
public const uint KeyUp = 82u;
public const uint KeyLeftCtrl = 224u;
public const uint KeyLeftShift = 225u;
public const uint KeyLeftAlt = 226u;
public const uint KeyRightShift = 229u;

bool inputBit(uint4 low, uint4 high, uint code)
{
    if (code >= InputKeyWords * 32u) return false;
    uint4 words = code < 128u ? low : high;
    return (words[(code >> 5u) & 3u] & (1u << (code & 31u))) != 0u;
}

bool keyHeld(KeyBits k, uint code) { return inputBit(k.held, k.heldHigh, code); }
bool keyPressed(KeyBits k, uint code) { return inputBit(k.pressed, k.pressedHigh, code); }
bool keyReleased(KeyBits k, uint code) { return inputBit(k.released, k.releasedHigh, code); }

/// -1, 0 or 1 from a pair of keys: `less` held pulls down, `more` held pushes up.
float keyAxis(KeyBits k, uint less, uint more) { return (keyHeld(k, more) ? 1.0 : 0.0) - (keyHeld(k, less) ? 1.0 : 0.0); }

/// A stick from WASD and the arrows, x right and y down, never longer than 1.
float2 keyStick(KeyBits k)
{
    float2 s = float2(keyAxis(k, KeyA, KeyD) + keyAxis(k, KeyLeft, KeyRight), keyAxis(k, KeyW, KeyS) + keyAxis(k, KeyUp, KeyDown));
    s = clamp(s, float2(-1.0, -1.0), float2(1.0, 1.0));
    float l = length(s);
    return l > 1.0 ? s / l : s;
}

/// One thread: the input entity made the first frame, then each frame this frame's input on it, against the last.
system input_ingest
    once
{
    list uint state[1];   // the input entity's id + 1

    if (state[0] == 0u) {
        let e = spawn;
        add KeyBits() to e;
        add Pointer() to e;
        state[0] = e.id + 1u;
        return;
    }
    uint id = state[0] - 1u;
    if (!has<KeyBits>(id) || !has<Pointer>(id)) return;

    KeyBits* k = at<KeyBits>(id);
    uint4 now = uint4(0u, 0u, 0u, 0u), nowHigh = uint4(0u, 0u, 0u, 0u);
    if (inputKeys.count >= InputKeyWords) {
        now = uint4(inputKeys[0], inputKeys[1], inputKeys[2], inputKeys[3]);
        nowHigh = uint4(inputKeys[4], inputKeys[5], inputKeys[6], inputKeys[7]);
    }
    k->pressed = now & ~k->held;
    k->pressedHigh = nowHigh & ~k->heldHigh;
    k->released = k->held & ~now;
    k->releasedHigh = k->heldHigh & ~nowHigh;
    k->held = now;
    k->heldHigh = nowHigh;

    Pointer* p = at<Pointer>(id);
    InputPointer sent;
    sent.at = p->at;
    sent.held = 0u;
    sent.wheel = 0;
    if (inputPointer.count > 0u) sent = inputPointer[0];
    p->moved = sent.at - p->at;
    p->at = sent.at;
    p->pressed = sent.held & ~p->held;
    p->released = p->held & ~sent.held;
    p->held = sent.held;
    p->wheel = sent.wheel;
}
