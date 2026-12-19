module engine.input;

// The player's input in the world. Each frame the host sends what is held (Spine/SpineInput.cs): a bit for every key
// by SDL scancode, the pointer on the world's target with its buttons and wheel, and every pad plugged in. input_ingest keeps it on one
// entity, the input, and works out from the frame before what was pressed and what was let go. A system reads it after
// input_ingest, from the entity input_ingest.state[0] - 1 names (0 there: no input yet), once it has<KeyBits>:
// `KeyBits k = get<KeyBits>(id)`, then keyHeld(k, KeyW), keyPressed(k, KeySpace), keyStick(k).
//
// A game listens for actions, not keys. It names its actions (0..31, a bit each) and spawns a Bind for every way of
// working one: `let b = spawn; add Bind(action: Dash, key: KeySpace) to b;`. A bind to an axis (ActionStickX..
// ActionStick2Y) pushes it by `push` while held; a bind to a pad's axis (`padAxis: PadLeftX`) pushes it as far as the
// stick is pushed, or works a button action once pushed past half way. input_binds runs every bind at once and
// input_actions gathers them on the input entity's Actions, after input_ingest: `Actions a = get<Actions>(id)`, then
// actionHeld(a, Dash), actionPressed(a, Dash), actionStick(a). The binds are entities, so a rebind is a change of data,
// never of code; a game keeps its binds in a shader data file (`pool Buffer binds[1] { type: Bind, rows: 32,
// file: "…" }`) and spawns one for each row that works anything (bindWorks), as game/swarm does.

public const uint InputKeyWords = 8u;   // 256 scancodes: every key but media and keypad extras

/// The pointer as sent: where on the target (pixels), the buttons held (1 left, 2 right, 4 middle), the wheel's turn.
public struct InputPointer {
    float2 at;
    uint held;
    int wheel;
};

inbox uint inputKeys[8];
public inbox InputPointer inputPointer[1];

/// A pad as sent, one row a pad plugged in: its buttons held (a bit a PadSouth.. code), its sticks (left x, y, right x,
/// y; -1..1, y down) and its triggers (0..1).
public struct InputGamepad {
    float4 sticks;
    float2 triggers;
    uint held;
    uint slot;
};

inbox InputGamepad inputGamepads[4];

/// Every key, a bit a scancode (0..127 in the first of each pair, 128..255 in the second): held now, pressed this
/// frame, let go this frame; and the scancode of a held key that types again this frame (0: none), the last one pressed.
/// Fields, not arrays: a component is sized with sizeof, which takes no array.
public component KeyBits {
    uint4 held;
    uint4 heldHigh;
    uint4 pressed;
    uint4 pressedHigh;
    uint4 released;
    uint4 releasedHigh;
    uint repeated = 0;
}

/// Seconds a held key waits before it types again, and between one and the next.
const float KeyRepeatDelay = 0.42;
const float KeyRepeatEvery = 1.0 / 30.0;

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

/// Every pad's buttons and sticks, gathered as one pad (any pad works it): buttons held, pressed this frame and let go
/// this frame (a bit a PadSouth.. code), the sticks (left x, y, right x, y; -1..1, y down, past the dead zone) and the
/// triggers (0..1), and how many pads are plugged in.
public component Gamepad {
    uint held;
    uint pressed;
    uint released;
    uint plugged;
    float4 sticks;
    float2 triggers;
}

/// One way to work an action: a key (an SDL scancode, 0 for none), pointer buttons (1 left, 2 right, 4 middle), pad
/// buttons (padBit(PadSouth) | …) and/or a pad axis (PadLeftX.., 0 for none). For an axis action, how far it pushes
/// while held (1 or -1), and the way a pad axis pushes it.
public component Bind {
    uint action;
    uint key = 0;
    uint buttons = 0;
    int push = 1;
    uint padButtons = 0;
    uint padAxis = 0;
}

/// Whether a bind (a row of a binds file) works anything; an empty row doesn't.
public bool bindWorks(Bind b) { return b.key != 0u || b.buttons != 0u || b.padButtons != 0u || b.padAxis != 0u; }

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

public bool actionHeld(Actions a, uint action) { return (a.held & (1u << action)) != 0u; }
public bool actionPressed(Actions a, uint action) { return (a.pressed & (1u << action)) != 0u; }
bool actionReleased(Actions a, uint action) { return (a.released & (1u << action)) != 0u; }
public float2 actionStick(Actions a) { return a.stick; }
public float2 actionStick2(Actions a) { return a.stick2; }

// Pad buttons, as SDL numbers them; a bind takes padBit(code).
public const uint PadSouth = 0u;
public const uint PadEast = 1u;
public const uint PadWest = 2u;
public const uint PadNorth = 3u;
public const uint PadBack = 4u;
public const uint PadGuide = 5u;
public const uint PadStart = 6u;
public const uint PadLeftStick = 7u;
public const uint PadRightStick = 8u;
public const uint PadLeftShoulder = 9u;
public const uint PadRightShoulder = 10u;
public const uint PadUp = 11u;
public const uint PadDown = 12u;
public const uint PadLeft = 13u;
public const uint PadRight = 14u;
public uint padBit(uint code) { return 1u << code; }

// Pad axes a bind may read (Bind.padAxis): the sticks (y down) and the triggers.
public const uint PadLeftX = 1u;
public const uint PadLeftY = 2u;
public const uint PadRightX = 3u;
public const uint PadRightY = 4u;
public const uint PadLeftTrigger = 5u;
public const uint PadRightTrigger = 6u;

/// How far a stick must go before it counts; past it the push grows from 0 again.
public const float PadDeadZone = 0.2;

public bool padHeld(Gamepad p, uint code) { return (p.held & (1u << code)) != 0u; }
public bool padPressed(Gamepad p, uint code) { return (p.pressed & (1u << code)) != 0u; }

/// No pad button: what padFirstPressed gives when none was pressed.
public const uint PadNone = 0xFFFFFFFFu;

/// The pad button pressed this frame with the lowest code (PadSouth..), PadNone for none: for a rebind screen.
uint padFirstPressed(Gamepad p) { return p.pressed == 0u ? PadNone : firstbitlow(p.pressed); }
bool padReleased(Gamepad p, uint code) { return (p.released & (1u << code)) != 0u; }

/// A pad axis (PadLeftX..PadRightTrigger) as it stands; 0 for none.
float padAxisValue(Gamepad p, uint axis)
{
    if (axis >= 1u && axis <= 4u) return p.sticks[axis - 1u];
    if (axis == 5u) return p.triggers.x;
    if (axis == 6u) return p.triggers.y;
    return 0.0;
}

/// A stick past its dead zone, the push grown from 0 at its edge, never longer than 1.
float2 padStick(float2 s)
{
    float l = length(s);
    if (l <= PadDeadZone) return float2(0.0, 0.0);
    return s / l * min(1.0, (l - PadDeadZone) / (1.0 - PadDeadZone));
}

// SDL scancodes for the keys games use most.
public const uint KeyA = 4u;
public const uint KeyB = 5u;
public const uint KeyC = 6u;
public const uint KeyD = 7u;
public const uint KeyE = 8u;
public const uint KeyF = 9u;
public const uint KeyJ = 13u;
public const uint KeyK = 14u;
public const uint KeyL = 15u;
public const uint KeyQ = 20u;
public const uint KeyR = 21u;
public const uint KeyS = 22u;
public const uint KeyW = 26u;
public const uint KeyX = 27u;
public const uint KeyY = 28u;
public const uint KeyZ = 29u;
public const uint Key1 = 30u;   // 1..9 then 0 follow on: Key1 + 8 is 9, Key1 + 9 is 0
public const uint KeyReturn = 40u;
public const uint KeyEscape = 41u;
public const uint KeyBackspace = 42u;
public const uint KeyTab = 43u;
public const uint KeySpace = 44u;
public const uint KeyCapsLock = 57u;
public const uint KeyF1 = 58u;   // F2..F12 follow on: KeyF1 + 7 is F8, KeyF1 + 11 is F12
public const uint KeyHome = 74u;
public const uint KeyPageUp = 75u;
public const uint KeyDelete = 76u;
public const uint KeyEnd = 77u;
public const uint KeyPageDown = 78u;
public const uint KeyRight = 79u;
public const uint KeyLeft = 80u;
public const uint KeyDown = 81u;
public const uint KeyUp = 82u;
public const uint KeyPadEnter = 88u;
public const uint KeyLeftCtrl = 224u;
public const uint KeyLeftShift = 225u;
public const uint KeyLeftAlt = 226u;
public const uint KeyLeftGui = 227u;
public const uint KeyRightCtrl = 228u;
public const uint KeyRightShift = 229u;
public const uint KeyRightAlt = 230u;

bool inputBit(uint4 low, uint4 high, uint code)
{
    if (code >= InputKeyWords * 32u) return false;
    uint4 words = code < 128u ? low : high;
    return (words[(code >> 5u) & 3u] & (1u << (code & 31u))) != 0u;
}

public bool keyHeld(KeyBits k, uint code) { return inputBit(k.held, k.heldHigh, code); }
public bool keyPressed(KeyBits k, uint code) { return inputBit(k.pressed, k.pressedHigh, code); }
/// Pressed this frame, or held long enough to type again: what typing and moving through a list listen for.
public bool keyTyped(KeyBits k, uint code) { return keyPressed(k, code) || (code != 0u && k.repeated == code); }
bool keyReleased(KeyBits k, uint code) { return inputBit(k.released, k.releasedHigh, code); }

/// The key pressed this frame with the lowest scancode, 0 for none: what a rebind screen waits for, to write into a
/// Bind's key.
public uint keyFirstPressed(KeyBits k)
{
    for (uint w = 0u; w < 8u; w++) {
        uint bits = w < 4u ? k.pressed[w] : k.pressedHigh[w - 4u];
        if (bits != 0u) return w * 32u + firstbitlow(bits);
    }
    return 0u;
}

/// -1, 0 or 1 from a pair of keys: `less` held pulls down, `more` held pushes up.
float keyAxis(KeyBits k, uint less, uint more) { return (keyHeld(k, more) ? 1.0 : 0.0) - (keyHeld(k, less) ? 1.0 : 0.0); }

/// Fixed-point steps a whole push, for summing analog pushes with atomics.
public const float InputPushSteps = 1024.0;

/// A stick from summed pushes (InputPushSteps a whole push): each axis clamped to -1..1, the whole never longer than 1.
float2 inputStick(int x, int y)
{
    float2 s = clamp(float2(float(x), float(y)) / InputPushSteps, float2(-1.0, -1.0), float2(1.0, 1.0));
    float l = length(s);
    return l > 1.0 ? s / l : s;
}


/// A stick from WASD and the arrows, x right and y down, never longer than 1.
float2 keyStick(KeyBits k)
{
    float2 s = float2(keyAxis(k, KeyA, KeyD) + keyAxis(k, KeyLeft, KeyRight), keyAxis(k, KeyW, KeyS) + keyAxis(k, KeyUp, KeyDown));
    return inputStick(int(s.x * InputPushSteps), int(s.y * InputPushSteps));
}

/// One thread: the input entity made the first frame, then each frame this frame's input on it, against the last.
public system input_ingest
    once
{
    list uint state[1];       // the input entity's id + 1
    list float repeatIn[1];   // seconds until the key repeating types again
    list uint repeating[1];   // its scancode, 0 for none

    if (state[0] == 0u) {
        let e = spawn;
        add KeyBits() to e;
        add Pointer() to e;
        add Gamepad() to e;
        add Actions() to e;
        state[0] = e.id + 1u;
        return;
    }
    uint id = state[0] - 1u;
    if (!has<KeyBits>(id) || !has<Pointer>(id) || !has<Gamepad>(id)) return;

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

    // The last key pressed repeats while it is held (a modifier pressed over it doesn't take its place).
    k->repeated = 0u;
    uint fresh = keyFirstPressed(*k);
    if (fresh != 0u && fresh < KeyLeftCtrl) {
        repeating[0] = fresh;
        repeatIn[0] = KeyRepeatDelay;
    } else if (repeating[0] != 0u && !keyHeld(*k, repeating[0])) {
        repeating[0] = 0u;
    } else if (repeating[0] != 0u) {
        repeatIn[0] -= dt;
        if (repeatIn[0] <= 0.0) {
            k->repeated = repeating[0];
            repeatIn[0] = max(repeatIn[0] + KeyRepeatEvery, 0.0);
        }
    }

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

    // Every pad as one: buttons and triggers together, each stick the furthest pushed of them.
    Gamepad* pad = at<Gamepad>(id);
    uint held = 0u;
    float2 left = float2(0.0, 0.0), right = float2(0.0, 0.0), triggers = float2(0.0, 0.0);
    uint plugged = min(inputGamepads.count, 4u);
    for (uint i = 0u; i < plugged; i++) {
        InputGamepad row = inputGamepads[i];
        held |= row.held;
        float2 l = padStick(row.sticks.xy), r = padStick(row.sticks.zw);
        if (length(l) > length(left)) left = l;
        if (length(r) > length(right)) right = r;
        triggers = max(triggers, saturate(row.triggers));
    }
    pad->pressed = held & ~pad->held;
    pad->released = pad->held & ~held;
    pad->held = held;
    pad->plugged = plugged;
    pad->sticks = float4(left, right);
    pad->triggers = triggers;
}

/// A thread a bind: what it works this frame, gathered in input_actions' lists (a bit an action, a sum an axis).
system input_binds
    after input_ingest
    each entity e (in Bind b)
{
    uint id = input_ingest.state[0];
    if (id == 0u || !has<KeyBits>(id - 1u) || !has<Pointer>(id - 1u) || !has<Gamepad>(id - 1u)) return;
    Gamepad pad = get<Gamepad>(id - 1u);
    bool on = (b.key != 0u && keyHeld(get<KeyBits>(id - 1u), b.key)) || (b.buttons & get<Pointer>(id - 1u).held) != 0u
        || (b.padButtons & pad.held) != 0u;
    float push = on ? float(b.push) : 0.0;
    if (b.padAxis != 0u) {
        float along = padAxisValue(pad, b.padAxis) * float(b.push);
        if (b.action >= 32u) push += along;   // an axis takes the stick as far as it goes, the wrong way too
        else on = on || along > 0.5;
    }
    if (b.action < 32u) {
        if (on) InterlockedOr(input_actions.now[0], 1u << b.action);
    }
    else if (b.action < 36u && push != 0.0)
        InterlockedAdd(input_actions.now[1u + b.action - 32u], asuint(int(round(push * InputPushSteps))));
}

/// One thread: the binds' frame on the input entity's Actions, against the frame before; the lists emptied for the next.
public system input_actions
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
