module engine.actions;
using engine.input;
using engine.sound as sound;
using engine.scene as scene;
using engine.settings as settings;
using engine.text as text;

// What the player does, by name, whatever key it is on:
//
//     using engine.actions as actions;
//     actions Moves in Screen.Playing {                  // listened to only then; without `in` always
//         Left: KeyF, KeyLeft, LeftStickLeft;            // up to three binds, and the player can change them
//         Jump: KeySpace, PadSouth, MouseLeft;
//         Save: Ctrl + KeyS;
//     }
//     if (actions.pressed(Moves.Jump)) Leap();
//
// In a FixedStep they are the step's own, as engine.input's Keys are. `Changes` has each press and release in order with its own time.
//
// - Each bind's press is a press, also while another bind of the action is down: two keys can take turns. The release comes with the last.
// - Of binds on the same key, the one with the most keys held goes first: Ctrl + S isn't also S.
// - Actions that come to be listened to while their key is down are held, without a press. Those that no longer are, are released.
// - While the player types text (engine.typing), a key is no action, unless Ctrl, Shift or Alt goes with it.
// - What the player changed is kept with their settings (engine.settings) once `keep` is called, by the action's name.

public const uint MouseLeft = 512, MouseMiddle = 513, MouseRight = 514;
/// Either of the two on a keyboard.
public const uint Ctrl = 256, Shift = 257, Alt = 258;
public const uint WheelUp = 640, WheelDown = 641;
public const uint LeftStickLeft = 1088, LeftStickRight = 1089, LeftStickUp = 1090, LeftStickDown = 1091;
public const uint RightStickLeft = 1092, RightStickRight = 1093, RightStickUp = 1094, RightStickDown = 1095;
public const uint LeftTrigger = 1096, RightTrigger = 1097;

const uint MostActions = 128, MostRows = 384, MostSets = 32, MostChanges = 128;
/// How far a stick or trigger goes to be down, and to be up again.
const float StickDown = 0.5, StickUp = 0.35;
const float RepeatDelay = 0.42, RepeatInterval = 1.0 / 30;

/// Every action, filled by what the compiler writes for the game's `actions` blocks. A bind is one word: a key's code, and up to two codes that
/// are held with it, 11 bits each.
public singleton Table {
    /// Which blocks are listened to, a bit each.
    uint sets;
    /// While it is true no action is heard.
    bool quiet;
    /// Goes up when a bind changes.
    uint version;
    uint count; uint setCount; uint made;
    bool take;
    uint rows[384]; uint first[384];
    uint ids[128]; uint setOf[128]; uint together[32];
    uint3 names[256]; uint3 setNames[64];
}

/// A press (`down` is 1) or release of an action. It happened `secondsAgo` before the time this frame or step shows, when the song was at
/// `songTime`: check isInSong(songCommand) (engine.sound) before judging by it.
public struct Change { uint action; uint down; float secondsAgo; float songTime; uint songCommand; float2 pointer; };
/// This frame's or step's, oldest first.
[EachClock] public singleton Changes { Change rows[128]; uint count; }

[EachClock] singleton Now { uint4 held; uint4 pressed; uint4 released; uint repeating; uint repeated; float repeatIn; }

/// What is down, as far as the changes were gone through, and which binds are on.
[EachClock] singleton Down { uint4 keys; uint4 keysHigh; uint pointer; uint pad; uint sticks; uint on[12]; uint sets; uint version; bool heard; bool typing; }

/// The bind the player is choosing a key for: see listen.
public singleton Listening { bool on; uint action; uint bind; uint modifier; uint sticks; }

/// Binds of an action the player changed, as their settings keep them.
[Saved] component ChangedBinds { uint id; uint3 binds; }

// ── Asking ──

public bool pressed(uint action) { return bitOf(Now.pressed, action); }
public bool released(uint action) { return bitOf(Now.released, action); }
public bool held(uint action) { return bitOf(Now.held, action); }
/// Pressed, or repeating because it is held. For going through lists.
public bool typed(uint action) { return pressed(action) || Now.repeated == action + 1; }

/// How far it is pressed, 0 to 1: a stick or trigger by how far it is moved, a key all the way.
public float value(uint action)
{
    if (action >= Table.count || !isListened(action)) return 0;
    float most = held(action) ? 1 : 0;
    if (most == 1) {
        // A key says all the way, a stick alone how far.
        bool key = false;
        float far = 0;
        for (uint b = 0; b < 3; b++) {
            uint row = action * 3 + b, code = Table.rows[row] & 2047;
            if (!isStick(code)) key = key || isOn(row);
            else far = max(far, stickValue(code - LeftStickLeft));
        }
        return key ? 1 : far;
    }
    for (uint b = 0; b < 3; b++) {
        uint code = Table.rows[action * 3 + b] & 2047;
        if (isStick(code)) most = max(most, stickValue(code - LeftStickLeft));
    }
    return most;
}

/// Four actions as a direction, y down and no longer than 1. Opposite ones cancel out, whichever was first.
public float2 direction(uint left, uint right, uint up, uint down)
{
    float2 way = float2(value(right) - value(left), value(down) - value(up));
    return way / max(length(way), 1);
}

// ── Changing binds: call these from systems that run once ──

/// A bind of up to three keys, the last of which sets it off: bindOf(KeyS, Ctrl). For pad buttons add PressPad.
public uint bindOf(uint code, uint with = 0, uint also = 0) { return code | with << 11 | also << 22; }
public uint bindAt(uint action, uint bind) { return Table.rows[action * 3 + bind]; }

/// Puts a bind (0 to 2) of an action on other keys; 0 on none.
public void change(uint action, uint bind, uint keys)
{
    for (uint b = 0; b < 3; b++)
        if (keys != 0 && b != bind && Table.rows[action * 3 + b] == keys) Table.rows[action * 3 + b] = 0;
    Table.rows[action * 3 + bind] = keys;
    Table.version++;
}

/// Back to the keys the game came with.
public void reset(uint action)
{
    for (uint b = 0; b < 3; b++) Table.rows[action * 3 + b] = Table.first[action * 3 + b];
    Table.version++;
}
public void resetAll() { for (uint i = 0; i < Table.count; i++) reset(i); }
public bool isChanged(uint action) { return any(bindsOf(action) != uint3(Table.first[action * 3], Table.first[action * 3 + 1], Table.first[action * 3 + 2])); }

/// The next key, button, stick or wheel turn is the bind's from then on, with the Ctrl, Shift and Alt held with it. Escape leaves it
/// as it was and Delete takes its key away. No action is heard meanwhile.
public void listen(uint action, uint bind)
{
    Listening.on = true;
    Listening.action = action;
    Listening.bind = bind;
    Listening.modifier = 0;
    Listening.sticks = 0xFFFFFFFF;
}
public void stopListening() { Listening.on = false; }

/// Another action that is listened to at the same time and has the same keys, + 1; 0 when there is none.
public uint clash(uint action, uint bind)
{
    uint keys = bindAt(action, bind);
    if (keys == 0) return 0;
    for (uint i = 0; i < Table.count * 3; i++)
        if (Table.rows[i] == keys && i / 3 != action && (Table.together[Table.setOf[action]] & (1 << Table.setOf[i / 3])) != 0) return i / 3 + 1;
    return 0;
}

/// Writes the player's changes to their settings.
public void Keep()
{
    ForgetChanged();
    KeepChanged();
    SaveSettings();
}
void ForgetChanged(Entity e, ChangedBinds) { cmd.Delete(e); }
[Threads(Table.count)] void KeepChanged(uint i) { if (isChanged(i)) cmd.Spawn(ChangedBinds(Table.ids[i], bindsOf(i)), scene.SceneId(settings.Kept)); }
void SaveSettings() { settings.save(); }

// ── Names ──

public void addName(inout text.Text t, uint action) { addPacked(t, Table.names[action * 2], Table.names[action * 2 + 1]); }
public void addSetName(inout text.Text t, uint set) { addPacked(t, Table.setNames[set * 2], Table.setNames[set * 2 + 1]); }
void addPacked(inout text.Text t, uint3 a, uint3 b)
{
    for (uint i = 0; i < 24; i++) {
        uint word = i < 12 ? a[i / 4] : b[i / 4 - 3], letter = (word >> (i % 4 * 8)) & 255;
        if (letter == 0) return;
        text.textAddChar(t, letter);
    }
}

/// A bind as the player reads it: "Ctrl + S". A key is named by its place on a US keyboard.
public void addKeys(inout text.Text t, uint keys)
{
    if (keys == 0) return;
    // One loop for all of it: each textAdd written out is a lot of code in every system that shows a key.
    for (uint i = 0; i < 48; i++) {
        uint part = 2 - i / 16, code = (keys >> (part * 11)) & 2047, letter = code == 0 ? 0 : keyLetter(code, i % 16);
        if (letter != 0) text.textAddChar(t, letter);
        else if (code != 0 && part != 0 && i % 16 != 15) { text.textAddChar(t, 32); text.textAddChar(t, 43); text.textAddChar(t, 32); }
        if (letter == 0) i |= 15;
    }
}

/// Letter `i` of a key's name; 0 after its last.
uint keyLetter(uint code, uint i)
{
    if (code >= KeyA && code <= KeyZ) return i == 0 ? 65 + code - KeyA : 0;
    if (code >= Key1 && code <= Key0) return i == 0 ? (code == Key0 ? 48 : 49 + code - Key1) : 0;
    uint4 name = keyName(code);
    uint letter = (name[i / 4] >> (i % 4 * 8)) & 255;
    switch (letter) { case 1: return 0x2192; case 2: return 0x2190; case 3: return 0x2193; case 4: return 0x2191; }
    return letter;
}

/// Up to 16 letters, four a word; 1 to 4 are the arrows right, left, down and up.
uint4 keyName(uint code)
{
    switch (code) {
        case KeyF1: return uint4(0x3146, 0x0, 0x0, 0x0);
        case KeyF2: return uint4(0x3246, 0x0, 0x0, 0x0);
        case KeyF3: return uint4(0x3346, 0x0, 0x0, 0x0);
        case KeyF4: return uint4(0x3446, 0x0, 0x0, 0x0);
        case KeyF5: return uint4(0x3546, 0x0, 0x0, 0x0);
        case KeyF6: return uint4(0x3646, 0x0, 0x0, 0x0);
        case KeyF7: return uint4(0x3746, 0x0, 0x0, 0x0);
        case KeyF8: return uint4(0x3846, 0x0, 0x0, 0x0);
        case KeyF9: return uint4(0x3946, 0x0, 0x0, 0x0);
        case KeyF10: return uint4(0x303146, 0x0, 0x0, 0x0);
        case KeyF11: return uint4(0x313146, 0x0, 0x0, 0x0);
        case KeyF12: return uint4(0x323146, 0x0, 0x0, 0x0);
        case 49: return uint4(0x5C, 0x0, 0x0, 0x0); // backslash
        case KeyReturn: return uint4(0x65746E45, 0x72, 0x0, 0x0); // Enter
        case KeyEscape: return uint4(0x637345, 0x0, 0x0, 0x0); // Esc
        case KeyBackspace: return uint4(0x6B636142, 0x63617073, 0x65, 0x0); // Backspace
        case KeyTab: return uint4(0x626154, 0x0, 0x0, 0x0); // Tab
        case KeySpace: return uint4(0x63617053, 0x65, 0x0, 0x0); // Space
        case 45: return uint4(0x2D, 0x0, 0x0, 0x0); // -
        case 46: return uint4(0x3D, 0x0, 0x0, 0x0); // =
        case 47: return uint4(0x5B, 0x0, 0x0, 0x0); // [
        case 48: return uint4(0x5D, 0x0, 0x0, 0x0); // ]
        case 51: return uint4(0x3B, 0x0, 0x0, 0x0); // ;
        case 52: return uint4(0x27, 0x0, 0x0, 0x0); // '
        case 53: return uint4(0x60, 0x0, 0x0, 0x0); // `
        case 54: return uint4(0x2C, 0x0, 0x0, 0x0); // ,
        case 55: return uint4(0x2E, 0x0, 0x0, 0x0); // .
        case 56: return uint4(0x2F, 0x0, 0x0, 0x0); // /
        case 57: return uint4(0x73706143, 0x636F4C20, 0x6B, 0x0); // Caps Lock
        case 73: return uint4(0x65736E49, 0x7472, 0x0, 0x0); // Insert
        case KeyHome: return uint4(0x656D6F48, 0x0, 0x0, 0x0); // Home
        case KeyPageUp: return uint4(0x65676150, 0x707520, 0x0, 0x0); // Page up
        case KeyDelete: return uint4(0x656C6544, 0x6574, 0x0, 0x0); // Delete
        case KeyEnd: return uint4(0x646E45, 0x0, 0x0, 0x0); // End
        case KeyPageDown: return uint4(0x65676150, 0x776F6420, 0x6E, 0x0); // Page down
        case KeyRight: return uint4(0x1, 0x0, 0x0, 0x0); // →
        case KeyLeft: return uint4(0x2, 0x0, 0x0, 0x0); // ←
        case KeyDown: return uint4(0x3, 0x0, 0x0, 0x0); // ↓
        case KeyUp: return uint4(0x4, 0x0, 0x0, 0x0); // ↑
        case KeyPadEnter: return uint4(0x206D754E, 0x65746E45, 0x72, 0x0); // Num Enter
        case KeyLeftCtrl: return uint4(0x7466654C, 0x72744320, 0x6C, 0x0); // Left Ctrl
        case KeyLeftShift: return uint4(0x7466654C, 0x69685320, 0x7466, 0x0); // Left Shift
        case KeyLeftAlt: return uint4(0x7466654C, 0x746C4120, 0x0, 0x0); // Left Alt
        case KeyRightCtrl: return uint4(0x68676952, 0x74432074, 0x6C72, 0x0); // Right Ctrl
        case KeyRightShift: return uint4(0x68676952, 0x68532074, 0x746669, 0x0); // Right Shift
        case KeyRightAlt: return uint4(0x68676952, 0x6C412074, 0x74, 0x0); // Right Alt
        case Ctrl: return uint4(0x6C727443, 0x0, 0x0, 0x0); // Ctrl
        case Shift: return uint4(0x66696853, 0x74, 0x0, 0x0); // Shift
        case Alt: return uint4(0x746C41, 0x0, 0x0, 0x0); // Alt
        case MouseLeft: return uint4(0x7466654C, 0x696C6320, 0x6B63, 0x0); // Left click
        case MouseMiddle: return uint4(0x6464694D, 0x6320656C, 0x6B63696C, 0x0); // Middle click
        case MouseRight: return uint4(0x68676952, 0x6C632074, 0x6B6369, 0x0); // Right click
        case WheelUp: return uint4(0x65656857, 0x7075206C, 0x0, 0x0); // Wheel up
        case WheelDown: return uint4(0x65656857, 0x6F64206C, 0x6E77, 0x0); // Wheel down
        case PressPad + PadSouth: return uint4(0x20646150, 0x74756F73, 0x68, 0x0); // Pad south
        case PressPad + PadEast: return uint4(0x20646150, 0x74736165, 0x0, 0x0); // Pad east
        case PressPad + PadWest: return uint4(0x20646150, 0x74736577, 0x0, 0x0); // Pad west
        case PressPad + PadNorth: return uint4(0x20646150, 0x74726F6E, 0x68, 0x0); // Pad north
        case PressPad + PadBack: return uint4(0x20646150, 0x6B636162, 0x0, 0x0); // Pad back
        case PressPad + PadStart: return uint4(0x20646150, 0x72617473, 0x74, 0x0); // Pad start
        case PressPad + PadLeftShoulder: return uint4(0x20646150, 0x314C, 0x0, 0x0); // Pad L1
        case PressPad + PadRightShoulder: return uint4(0x20646150, 0x3152, 0x0, 0x0); // Pad R1
        case PressPad + PadUp: return uint4(0x20646150, 0x4, 0x0, 0x0); // Pad ↑
        case PressPad + PadDown: return uint4(0x20646150, 0x3, 0x0, 0x0); // Pad ↓
        case PressPad + PadLeft: return uint4(0x20646150, 0x2, 0x0, 0x0); // Pad ←
        case PressPad + PadRight: return uint4(0x20646150, 0x1, 0x0, 0x0); // Pad →
        case LeftStickLeft: return uint4(0x7466654C, 0x69747320, 0x2206B63, 0x0); // Left stick ←
        case LeftStickRight: return uint4(0x7466654C, 0x69747320, 0x1206B63, 0x0); // Left stick →
        case LeftStickUp: return uint4(0x7466654C, 0x69747320, 0x4206B63, 0x0); // Left stick ↑
        case LeftStickDown: return uint4(0x7466654C, 0x69747320, 0x3206B63, 0x0); // Left stick ↓
        case RightStickLeft: return uint4(0x68676952, 0x74732074, 0x206B6369, 0x2); // Right stick ←
        case RightStickRight: return uint4(0x68676952, 0x74732074, 0x206B6369, 0x1); // Right stick →
        case RightStickUp: return uint4(0x68676952, 0x74732074, 0x206B6369, 0x4); // Right stick ↑
        case RightStickDown: return uint4(0x68676952, 0x74732074, 0x206B6369, 0x3); // Right stick ↓
        case LeftTrigger: return uint4(0x7466654C, 0x69727420, 0x72656767, 0x0); // Left trigger
        case RightTrigger: return uint4(0x68676952, 0x72742074, 0x65676769, 0x72); // Right trigger
    }
    // "Key" and its code.
    return uint4(0x2079654B, 48 + code / 1000 | (48 + code / 100 % 10) << 8 | (48 + code / 10 % 10) << 16 | (48 + code % 10) << 24, 0, 0);
}

// ── What the compiler writes calls these ──

public void defineSet(uint set, uint together, uint3 a, uint3 b)
{
    Table.together[set] = together;
    Table.setNames[set * 2] = a;
    Table.setNames[set * 2 + 1] = b;
}
public void define(uint action, uint set, uint id, uint3 binds, uint3 a, uint3 b)
{
    Table.setOf[action] = set;
    Table.ids[action] = id;
    Table.names[action * 2] = a;
    Table.names[action * 2 + 1] = b;
    for (uint k = 0; k < 3; k++) Table.rows[action * 3 + k] = Table.first[action * 3 + k] = binds[k];
}
public void defined(uint made, uint count, uint sets)
{
    Table.made = made;
    Table.count = count;
    Table.setCount = sets;
    Table.version++;
    Table.take = true;
}

// ── Hearing ──

void BeforeFrame()
{
    TellLoaded();
    if (Table.take) { TakeChanged(); Taken(); }
    HearFrame();
    if (Listening.on) Choose();
}
void BeforeStep() { HearStep(); }

void TellLoaded(settings.Loaded l) { Table.take = true; }
void TakeChanged(in ChangedBinds c)
{
    for (uint i = 0; i < Table.count; i++)
        if (Table.ids[i] == c.id)
            for (uint k = 0; k < 3; k++) Table.rows[i * 3 + k] = c.binds[k];
}
void Taken() { Table.take = false; Table.version++; }

void HearFrame() { hear(); }
void HearStep() { hear(); }

void hear()
{
    Now.pressed = Now.released = uint4(0, 0, 0, 0);
    Changes.count = 0;
    if (Table.count == 0) return;
    bool heard = !Table.quiet && !Listening.on;
    uint sets = heard ? Table.sets : 0;
    bool typing = TextFocus.typing, turns = sets != Down.sets || Table.version != Down.version || typing != Down.typing;
    Down.typing = typing;
    if (turns) settle(sets, heard && Down.heard && Table.version == Down.version);
    Down.sets = sets;
    Down.version = Table.version;
    Down.heard = heard;

    for (uint i = 0; i < Buttons.count; i++) goThrough(Buttons.rows[i]);
    uint sticks = sticksDown(Down.sticks), turned = sticks ^ Down.sticks;
    while (turned != 0) {
        uint s = firstbitlow(turned);
        turned &= turned - 1;
        goThrough(nowAt(LeftStickLeft + s, (sticks >> s) & 1));
    }
    if (Pointer.wheel != 0) {
        uint code = Pointer.wheel > 0 ? WheelUp : WheelDown;
        goThrough(nowAt(code, 1));
        goThrough(nowAt(code, 0));
    }

    Now.repeated = 0;
    if (Now.repeating != 0 && !held(Now.repeating - 1)) Now.repeating = 0;
    else if (Now.repeating != 0 && !pressed(Now.repeating - 1)) {
        Now.repeatIn -= dt;
        if (Now.repeatIn <= 0) { Now.repeated = Now.repeating; Now.repeatIn = max(Now.repeatIn + RepeatInterval, 0); }
    }
}

/// A change of what has no time of its own, a stick or the wheel: it is now.
ButtonChange nowAt(uint code, uint down)
{
    ButtonChange b = { Pointer.position, code, down, 0, sound.Music.position, sound.Music.placedBy };
    return b;
}

/// After other binds or blocks are listened to: what is on and no longer should be is released. What should be and isn't is on without a press
/// when only the blocks changed. A key that was just chosen for a bind has to go up first.
void settle(uint sets, bool silent)
{
    for (uint row = 0; row < Table.count * 3; row++) {
        uint keys = Table.rows[row];
        bool should = keys != 0 && !isLetter(keys) && (sets & (1 << Table.setOf[row / 3])) != 0 && isDown(keys & 2047) && areHeld(keys);
        if (isOn(row) && !should) turnOff(row, nowAt(0, 0));
        else if (!isOn(row) && should && silent) { Down.on[row >> 5] |= 1 << (row & 31); setBit(Now.held, row / 3, true); }
    }
}

void goThrough(ButtonChange b)
{
    if (b.down == 0) {
        for (uint row = 0; row < Table.count * 3; row++)
            if (isOn(row) && uses(Table.rows[row], b.code)) {
                // Of two Ctrls one can still be down.
                setDown(b.code, false);
                if (!isDown(Table.rows[row] & 2047) || !areHeld(Table.rows[row])) turnOff(row, b);
            }
        setDown(b.code, false);
        return;
    }
    setDown(b.code, true);
    uint most = 0;
    for (uint row = 0; row < Table.count * 3; row++)
        if (setsOff(row, b.code)) most = max(most, withs(Table.rows[row]));
    for (uint row = 0; row < Table.count * 3; row++)
        if (setsOff(row, b.code) && withs(Table.rows[row]) == most) turnOn(row, b);
}

void turnOn(uint row, ButtonChange b)
{
    uint action = row / 3;
    Down.on[row >> 5] |= 1 << (row & 31);
    setBit(Now.held, action, true);
    setBit(Now.pressed, action, true);
    Now.repeating = action + 1;
    Now.repeatIn = RepeatDelay;
    tell(action, 1, b);
}

void turnOff(uint row, ButtonChange b)
{
    uint action = row / 3;
    Down.on[row >> 5] &= ~(1 << (row & 31));
    if (isOn(action * 3) || isOn(action * 3 + 1) || isOn(action * 3 + 2)) return;
    setBit(Now.held, action, false);
    setBit(Now.released, action, true);
    tell(action, 0, b);
}

void tell(uint action, uint down, ButtonChange b)
{
    if (Changes.count >= MostChanges) return;
    Change c = { action, down, b.secondsAgo, b.songTime, b.songCommand, b.pointer };
    Changes.rows[Changes.count++] = c;
}

bool bitOf(uint4 bits, uint i) { return i < MostActions && (bits[i >> 5] & (1 << (i & 31))) != 0; }
void setBit(inout uint4 bits, uint i, bool on) { if (on) bits[i >> 5] |= 1 << (i & 31); else bits[i >> 5] &= ~(1 << (i & 31)); }
bool isOn(uint row) { return (Down.on[row >> 5] & (1 << (row & 31))) != 0; }
bool isListened(uint action) { return (Down.sets & (1 << Table.setOf[action])) != 0; }
uint3 bindsOf(uint action) { return uint3(Table.rows[action * 3], Table.rows[action * 3 + 1], Table.rows[action * 3 + 2]); }

/// How many keys are held with a bind's last.
uint withs(uint keys) { return (keys >> 22) != 0 ? 2 : (keys >> 11) != 0 ? 1 : 0; }
bool isKey(uint wanted, uint code)
{
    if (wanted == Ctrl) return code == KeyLeftCtrl || code == KeyRightCtrl;
    if (wanted == Shift) return code == KeyLeftShift || code == KeyRightShift;
    if (wanted == Alt) return code == KeyLeftAlt || code == KeyRightAlt;
    return wanted == code && code != 0;
}
bool uses(uint keys, uint code) { return isKey(keys & 2047, code) || isKey((keys >> 11) & 2047, code) || isKey(keys >> 22, code); }
bool areHeld(uint keys)
{
    uint a = (keys >> 11) & 2047, b = keys >> 22;
    return (a == 0 || isDown(a)) && (b == 0 || isDown(b));
}
bool setsOff(uint row, uint code)
{
    uint keys = Table.rows[row];
    return keys != 0 && !isLetter(keys) && isKey(keys & 2047, code) && (Down.sets & (1 << Table.setOf[row / 3])) != 0 && areHeld(keys);
}

/// A key without others while the player types.
bool isLetter(uint keys) { return Down.typing && keys < 256; }

bool isStick(uint code) { return code >= LeftStickLeft && code <= RightTrigger; }

bool isDown(uint code)
{
    if (code == Ctrl) return isCodeDown(KeyLeftCtrl) || isCodeDown(KeyRightCtrl);
    if (code == Shift) return isCodeDown(KeyLeftShift) || isCodeDown(KeyRightShift);
    if (code == Alt) return isCodeDown(KeyLeftAlt) || isCodeDown(KeyRightAlt);
    return isCodeDown(code);
}

bool isCodeDown(uint code)
{
    uint bit = 1 << (code & 31);
    if (code < 128) return (Down.keys[code >> 5] & bit) != 0;
    if (code < 256) return (Down.keysHigh[(code >> 5) & 3] & bit) != 0;
    if (isStick(code)) return (Down.sticks & bit) != 0;
    return ((code >= PressPad ? Down.pad : code < WheelUp ? Down.pointer : 0) & bit) != 0;
}

void setDown(uint code, bool down)
{
    uint bit = 1 << (code & 31), on = down ? bit : 0;
    if (code < 128) Down.keys[code >> 5] = (Down.keys[code >> 5] & ~bit) | on;
    else if (code < 256) Down.keysHigh[(code >> 5) & 3] = (Down.keysHigh[(code >> 5) & 3] & ~bit) | on;
    else if (isStick(code)) Down.sticks = (Down.sticks & ~bit) | on;
    else if (code >= PressPad) Down.pad = (Down.pad & ~bit) | on;
    else if (code < WheelUp) Down.pointer = (Down.pointer & ~bit) | on;
}

/// How far a stick is in direction `s`, or a trigger, in the order of their codes.
float stickValue(uint s)
{
    if (s >= 8) return s == 8 ? Pad.triggers.x : Pad.triggers.y;
    float v = Pad.sticks[(s >> 2) * 2 + ((s >> 1) & 1)];
    return saturate((s & 1) == 0 ? -v : v);
}

/// Which stick directions and triggers are down, a bit each, when `was` were.
uint sticksDown(uint was)
{
    uint bits = 0;
    for (uint s = 0; s < 10; s++)
        if (stickValue(s) > ((was & (1 << s)) != 0 ? StickUp : StickDown)) bits |= 1 << s;
    return bits;
}

/// Takes the key the player chooses.
void Choose()
{
    for (uint i = 0; i < Buttons.count && Listening.on; i++) {
        ButtonChange b = Buttons.rows[i];
        bool modifier = b.code >= KeyLeftCtrl && b.code <= KeyRightAlt;
        if (b.down == 0) { if (b.code == Listening.modifier) choose(b.code); }
        else if (b.code == KeyEscape) Listening.on = false;
        else if (b.code == KeyDelete) choose(0);
        else if (modifier) Listening.modifier = b.code;
        else choose(withModifiers(b.code));
    }
    uint sticks = sticksDown(0);
    if (Listening.on && (sticks & ~Listening.sticks) != 0) choose(withModifiers(LeftStickLeft + firstbitlow(sticks & ~Listening.sticks)));
    Listening.sticks &= sticks;
    if (Listening.on && Pointer.wheel != 0) choose(withModifiers(Pointer.wheel > 0 ? WheelUp : WheelDown));
}

void choose(uint keys)
{
    change(Listening.action, Listening.bind, keys);
    Listening.on = false;
}

uint withModifiers(uint code)
{
    uint held[2] = { 0, 0 }, count = 0;
    if (isDown(Ctrl)) held[count++] = Ctrl;
    if (isDown(Shift)) held[count++] = Shift;
    if (isDown(Alt) && count < 2) held[count++] = Alt;
    return bindOf(code, held[0], held[1]);
}
