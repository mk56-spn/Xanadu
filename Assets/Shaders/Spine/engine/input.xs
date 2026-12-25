module engine.input;

// Player input. The singletons Keys, Pointer and Pad hold what is held, pressed and released this frame, which is enough for
// menus. In a FixedStep they are the step's own: a press belongs to the step whose time it fell in, however long the frame
// was, so a game asks in its steps and gets each press once. What is pressed while GameClock is paused is only the frame's. A game that judges input needs to know when it happened, which is between frames: the
// events KeyPress and KeyRelease say so, and so do buttonChanges and pointerMoves, the same in order. The host sends it all
// (Spine/SpineInput.cs, Spine/SpineInputLog.cs).

/// A key, pointer button or pad button was pressed. `code` is an SDL scancode (KeyA…), PressPointer + 0 left, 1 middle,
/// 2 right, or PressPad + a Pad… code. It happened `secondsAgo` before the time this frame shows, when the song was at
/// `songTime`, with the pointer at `pointer`. Check isInSong(songCommand) (engine.sound) before judging by `songTime`.
[EachClock] public event KeyPress {
    uint code;
    float secondsAgo;
    float songTime;
    uint songCommand;
    float2 pointer;
}

/// It was let go: the same as KeyPress. Every KeyPress gets one, also when the window loses the keyboard.
[EachClock] public event KeyRelease {
    uint code;
    float secondsAgo;
    float songTime;
    uint songCommand;
    float2 pointer;
}

/// Keyboard state, one bit per scancode (0..127, then 128..255 in the High fields). `repeated` is the key that repeats this
/// frame because it is held; 0 is none.
[EachClock] public singleton Keys {
    uint4 held; uint4 heldHigh;
    uint4 pressed; uint4 pressedHigh;
    uint4 released; uint4 releasedHigh;
    uint repeated;
    uint repeating;
    float repeatIn;
}

/// Pointer position on the target in pixels, its movement since the last frame, its buttons (1 left, 2 right, 4 middle) and
/// the wheel steps this frame.
[EachClock] public singleton Pointer {
    float2 position;
    float2 moved;
    uint held; uint pressed; uint released;
    int wheel;
}

/// All gamepads combined: buttons (one bit per Pad… code), the left and right sticks (left x, y, right x, y; -1..1, y down,
/// dead zone applied; the pad with the largest deflection is used), the triggers (0..1) and how many pads are connected.
[EachClock] public singleton Pad {
    uint held; uint pressed; uint released;
    uint plugged;
    float4 sticks;
    float2 triggers;
}

/// While the player types text, a plain key is a letter and no action (engine.typing sets it).
public singleton TextFocus { bool typing; }

struct InputPointer { float2 position; uint held; int wheel; };
struct InputGamepad { float4 sticks; float2 triggers; uint held; uint slot; };

/// A press (`down` is 1) or release, as KeyPress and KeyRelease.
public struct ButtonChange { float2 pointer; uint code; uint down; float secondsAgo; float songTime; uint songCommand; };

/// The pointer came to `position`, timed as a KeyPress is.
public struct PointerMove { float2 position; float secondsAgo; float songTime; uint songCommand; };

inbox uint inputKeys[8];
inbox InputPointer inputPointer[1];
inbox InputGamepad inputGamepads[4];

/// This frame's presses and releases, oldest first. More than 64 wait for the next frame.
public inbox ButtonChange buttonChanges[64];
/// Where the pointer went this frame, oldest first; the last is Pointer.position. More than 256 are thinned out evenly.
public inbox PointerMove pointerMoves[256];

/// The presses and releases of this frame, or of the step in a FixedStep, oldest first.
[EachClock] public singleton Buttons { ButtonChange rows[64]; uint count; }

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
    repeatKeys();

    InputPointer sent = { Pointer.position, 0, 0 };
    if (inputPointer.count > 0) sent = inputPointer[0];
    Pointer.moved = sent.position - Pointer.position;
    Pointer.position = sent.position;
    Pointer.pressed = sent.held & ~Pointer.held;
    Pointer.released = Pointer.held & ~sent.held;
    Pointer.held = sent.held;
    Pointer.wheel = sent.wheel;

    PadState pads = readPads();
    Pad.pressed = pads.held & ~Pad.held;
    Pad.released = Pad.held & ~pads.held;
    Pad.held = pads.held;
    Pad.plugged = pads.plugged;
    Pad.sticks = pads.sticks;
    Pad.triggers = pads.triggers;

    Buttons.count = min(buttonChanges.count, 64);
    for (uint i = 0; i < Buttons.count; i++) {
        ButtonChange b = buttonChanges[i];
        Buttons.rows[i] = b;
        if (b.down != 0) cmd.Emit(KeyPress(b.code, b.secondsAgo, b.songTime, b.songCommand, b.pointer));
        else cmd.Emit(KeyRelease(b.code, b.secondsAgo, b.songTime, b.songCommand, b.pointer));
    }
}

/// What the player did that no step has seen yet, each at its tick of GameClock, and what the steps have seen go down.
struct WaitingButton { float2 pointer; uint code; uint down; uint tick; float songTime; uint songCommand; };
struct WaitingMove { float2 position; uint tick; };
[Uncompared] singleton Waiting {
    WaitingButton buttons[128]; uint buttonCount; uint buttonsSeen;
    WaitingMove moves[512]; uint moveCount; uint movesSeen;
    int wheel;
    float4 sticks; float2 triggers; uint plugged;
}
/// One bit a code the steps hold down: keys, then the pointer's buttons and the pads'.
singleton StepHeld { uint4 keys; uint4 keysHigh; uint pointer; uint pad; }

/// The tick `secondsAgo` before this frame's time, worked out from its whole seconds so that it stays exact.
uint tickAt(float secondsAgo)
{
    float whole = floor(time);
    return uint(whole) * GameClock.second + uint(int(round((time - whole - secondsAgo) * float(GameClock.second))));
}

/// Before a frame's steps: what the last frame's took goes, and this frame's input waits for the step its time falls in.
void BeforeSteps()
{
    uint kept = 0;
    for (uint i = Waiting.buttonsSeen; i < Waiting.buttonCount; i++) Waiting.buttons[kept++] = Waiting.buttons[i];
    for (uint i = 0; i < min(buttonChanges.count, 64) && kept < 128; i++) {
        ButtonChange b = buttonChanges[i];
        WaitingButton w = { b.pointer, b.code, b.down, tickAt(b.secondsAgo), b.songTime, b.songCommand };
        Waiting.buttons[kept++] = w;
    }
    // A game that stands still hears only of what it holds coming up, once it goes on.
    if (GameClock.paused) {
        uint held = 0;
        for (uint i = 0; i < kept; i++)
            if (Waiting.buttons[i].down == 0 && stepHolds(Waiting.buttons[i].code)) Waiting.buttons[held++] = Waiting.buttons[i];
        kept = held;
    }
    Waiting.buttonCount = kept;
    Waiting.buttonsSeen = 0;

    uint way = 0, count = min(pointerMoves.count, 256);
    uint first = max(Waiting.movesSeen, Waiting.moveCount + count > 512 + Waiting.movesSeen ? Waiting.moveCount + count - 512 : 0);
    for (uint i = first; i < Waiting.moveCount; i++) Waiting.moves[way++] = Waiting.moves[i];
    for (uint i = 0; i < count; i++) {
        WaitingMove m = { pointerMoves[i].position, tickAt(pointerMoves[i].secondsAgo) };
        Waiting.moves[way++] = m;
    }
    if (GameClock.paused && way > 1) { Waiting.moves[0] = Waiting.moves[way - 1]; way = 1; }
    Waiting.moveCount = way;
    Waiting.movesSeen = 0;

    int turned = inputPointer.count > 0 ? inputPointer[0].wheel : 0;
    Waiting.wheel = GameClock.paused ? 0 : Waiting.wheel + turned;
    PadState pads = readPads();
    Waiting.sticks = pads.sticks;
    Waiting.triggers = pads.triggers;
    Waiting.plugged = pads.plugged;
}

/// Before each step: the presses, releases and moves up to its time.
void BeforeStep()
{
    uint4 pressed = uint4(0, 0, 0, 0), pressedHigh = pressed, released = pressed, releasedHigh = pressed;
    uint3 down = uint3(0, 0, 0), up = uint3(0, 0, 0); // Of the pointer and the pads, by codeGroup.
    uint i = Waiting.buttonsSeen, seen = 0;
    for (; i < Waiting.buttonCount && seen < 64; i++) {
        WaitingButton b = Waiting.buttons[i];
        if (int(GameClock.at - b.tick) < 0) break;
        float ago = float(GameClock.at - b.tick) / float(GameClock.second);
        ButtonChange change = { b.pointer, b.code, b.down, ago, b.songTime, b.songCommand };
        Buttons.rows[seen++] = change;
        uint group = codeGroup(b.code), bit = 1 << (b.code & 31), word = (b.code >> 5) & 3;
        if (b.down != 0) {
            if (group == 0) { if (b.code < 128) pressed[word] |= bit; else pressedHigh[word] |= bit; } else down[group] |= bit;
            if (group == 0) { if (b.code < 128) StepHeld.keys[word] |= bit; else StepHeld.keysHigh[word] |= bit; }
            else if (group == 1) StepHeld.pointer |= bit; else StepHeld.pad |= bit;
            cmd.Emit(KeyPress(b.code, ago, b.songTime, b.songCommand, b.pointer));
        } else {
            if (group == 0) { if (b.code < 128) released[word] |= bit; else releasedHigh[word] |= bit; } else up[group] |= bit;
            if (group == 0) { if (b.code < 128) StepHeld.keys[word] &= ~bit; else StepHeld.keysHigh[word] &= ~bit; }
            else if (group == 1) StepHeld.pointer &= ~bit; else StepHeld.pad &= ~bit;
            cmd.Emit(KeyRelease(b.code, ago, b.songTime, b.songCommand, b.pointer));
        }
    }
    Waiting.buttonsSeen = i;
    Buttons.count = seen;

    Keys.pressed = pressed; Keys.pressedHigh = pressedHigh;
    Keys.released = released; Keys.releasedHigh = releasedHigh;
    Keys.held = StepHeld.keys; Keys.heldHigh = StepHeld.keysHigh;
    repeatKeys();

    float2 at = Pointer.position;
    uint m = Waiting.movesSeen;
    for (; m < Waiting.moveCount && int(GameClock.at - Waiting.moves[m].tick) >= 0; m++) at = Waiting.moves[m].position;
    Waiting.movesSeen = m;
    Pointer.moved = at - Pointer.position;
    Pointer.position = at;
    Pointer.pressed = pointerBits(down[1]); Pointer.released = pointerBits(up[1]); Pointer.held = pointerBits(StepHeld.pointer);
    Pointer.wheel = Waiting.wheel;
    Waiting.wheel = 0;

    Pad.pressed = down[2]; Pad.released = up[2]; Pad.held = StepHeld.pad;
    Pad.plugged = Waiting.plugged; Pad.sticks = Waiting.sticks; Pad.triggers = Waiting.triggers;
}

/// 0 a key, 1 a pointer button, 2 a pad's.
uint codeGroup(uint code) { return code >= PressPad ? 2 : code >= PressPointer ? 1 : 0; }

/// The pointer's buttons as Pointer has them (1 left, 2 right, 4 middle) from a bit a code (0 left, 1 middle, 2 right).
uint pointerBits(uint codes) { return (codes & 1) | ((codes >> 1) & 2) | ((codes << 1) & 4); }

bool stepHolds(uint code)
{
    uint group = codeGroup(code);
    if (group == 0) return keyBit(StepHeld.keys, StepHeld.keysHigh, code);
    return ((group == 1 ? StepHeld.pointer : StepHeld.pad) & (1 << (code & 31))) != 0;
}

/// Which held key types again, from what was just pressed and what is held.
void repeatKeys()
{
    uint fresh = firstKey(Keys.pressed, Keys.pressedHigh);
    Keys.repeated = 0;
    if (fresh != 0 && fresh < KeyLeftCtrl) {
        Keys.repeating = fresh;
        Keys.repeatIn = KeyRepeatDelay;
    } else if (Keys.repeating != 0 && !keyBit(Keys.held, Keys.heldHigh, Keys.repeating)) {
        Keys.repeating = 0;
    } else if (Keys.repeating != 0) {
        Keys.repeatIn -= dt;
        if (Keys.repeatIn <= 0) {
            Keys.repeated = Keys.repeating;
            Keys.repeatIn = max(Keys.repeatIn + KeyRepeatInterval, 0);
        }
    }
}

/// Where the pointer was `secondsAgo` before the time this frame shows, back to the frame before.
public float2 pointerAt(float secondsAgo)
{
    float2 at = Pointer.position - Pointer.moved;
    for (uint i = 0; i < min(pointerMoves.count, 256); i++) {
        if (pointerMoves[i].secondsAgo < secondsAgo) break;
        at = pointerMoves[i].position;
    }
    return at;
}

/// Stick input with the dead zone removed and rescaled to 0..1.
struct PadState { float4 sticks; float2 triggers; uint held; uint plugged; };

/// All pads as one, as they stand this frame.
PadState readPads()
{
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
    PadState all = { float4(left, right), triggers, held, plugged };
    return all;
}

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
public const uint KeyMinus = 45, KeyEquals = 46;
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
public const uint KeyPadMinus = 86, KeyPadPlus = 87;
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
