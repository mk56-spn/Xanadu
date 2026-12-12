module engine.input;

// The player's input in the world. Each frame the host sends what is held (Spine/SpineInput.cs): a bit for every key
// by SDL scancode, and the pointer on the world's target with its buttons and wheel. input_ingest keeps it on one
// entity, the input, and works out from the frame before what was pressed and what was let go. A system reads it after
// input_ingest, from the entity input_ingest.state[0] - 1 names (0 there: no input yet), once it has<KeyBits>:
// `KeyBits k = get<KeyBits>(id)`, then keyHeld(k, KeyW), keyPressed(k, KeySpace), keyStick(k).
//
// A game listens for actions, not keys. It names its actions (0..31, a bit each) and spawns a Bind for every way of
// working one: `let b = spawn; add Bind(action: Dash, key: KeySpace) to b;`. A bind to an axis (ActionStickX..
// ActionStick2Y) pushes it by `push` while held. input_binds runs every bind at once and input_actions gathers them on
// the input entity's Actions, after input_ingest: `Actions a = get<Actions>(id)`, then actionHeld(a, Dash),
// actionPressed(a, Dash), actionStick(a). The binds are entities, so a rebind is a change of data, never of code.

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

/// One way to work an action: a key (an SDL scancode, 0 for none) and/or pointer buttons (1 left, 2 right, 4 middle).
/// For an axis action, how far it pushes while held (1 or -1).
public component Bind {
    uint action;
    uint key = 0;
    uint buttons = 0;
    int push = 1;
}

/// The game's actions this frame, on the input entity: a bit an action held, pressed this frame and let go this
/// frame, and the two sticks the axis binds push (x right, y down, each never longer than 1).
public component Actions {
    uint held;
    uint pressed;
    uint released;
    float2 stick;
    float2 stick2;
}

/// The axes a bind may push, past the 32 action bits.
public const uint ActionStickX = 32u;
public const uint ActionStickY = 33u;
public const uint ActionStick2X = 34u;
public const uint ActionStick2Y = 35u;

bool actionHeld(Actions a, uint action) { return (a.held & (1u << action)) != 0u; }
bool actionPressed(Actions a, uint action) { return (a.pressed & (1u << action)) != 0u; }
bool actionReleased(Actions a, uint action) { return (a.released & (1u << action)) != 0u; }
float2 actionStick(Actions a) { return a.stick; }
float2 actionStick2(Actions a) { return a.stick2; }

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

/// A stick from summed pushes: each axis clamped to -1..1, the whole never longer than 1.
float2 inputStick(int x, int y)
{
    float2 s = clamp(float2(float(x), float(y)), float2(-1.0, -1.0), float2(1.0, 1.0));
    float l = length(s);
    return l > 1.0 ? s / l : s;
}


/// A stick from WASD and the arrows, x right and y down, never longer than 1.
float2 keyStick(KeyBits k)
{
    return inputStick(int(keyAxis(k, KeyA, KeyD) + keyAxis(k, KeyLeft, KeyRight)), int(keyAxis(k, KeyW, KeyS) + keyAxis(k, KeyUp, KeyDown)));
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
        add Actions() to e;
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

/// A thread a bind: what it works this frame, gathered in input_actions' lists (a bit an action, a sum an axis).
system input_binds
    after input_ingest
    each entity e (in Bind b)
{
    uint id = input_ingest.state[0];
    if (id == 0u || !has<KeyBits>(id - 1u) || !has<Pointer>(id - 1u)) return;
    bool on = (b.key != 0u && keyHeld(get<KeyBits>(id - 1u), b.key)) || (b.buttons & get<Pointer>(id - 1u).held) != 0u;
    if (!on) return;
    if (b.action < 32u)
        InterlockedOr(input_actions.now[0], 1u << b.action);
    else if (b.action < 36u)
        InterlockedAdd(input_actions.now[1u + b.action - 32u], asuint(b.push));
}

/// One thread: the binds' frame on the input entity's Actions, against the frame before; the lists emptied for the next.
system input_actions
    after input_binds
    once
{
    list uint now[5];   // the action bits held, then the four axes' sums (as int bits)

    uint id = input_ingest.state[0];
    if (id == 0u || !has<Actions>(id - 1u)) return;
    Actions* a = at<Actions>(id - 1u);
    a->pressed = now[0] & ~a->held;
    a->released = a->held & ~now[0];
    a->held = now[0];
    a->stick = inputStick(asint(now[1]), asint(now[2]));
    a->stick2 = inputStick(asint(now[3]), asint(now[4]));
    for (uint i = 0u; i < 5u; i++)
        now[i] = 0u;
}
