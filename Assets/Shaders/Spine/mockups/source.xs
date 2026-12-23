module mockups.source;
using engine.text;
using mockups.kit as kit;
using ui.ui2d as ui;
using ui.theme;

// The source file every mock-up shows, with its colours: a line is a widget, and each of its characters has a Syntax role.

public const uint Lines = 51;

public Characters sourceLine(uint i)
{
    switch (i) {
        case 0: return "module traversal.streams;";
        case 1: return "using engine.input;";
        case 2: return "using traversal.route as route;";
        case 4: return "// A stream is a path of timed notes. An arm locks onto its";
        case 5: return "// head when the character is in range of it.";
        case 7: return "const float LockRange = 320;";
        case 8: return "const float SnapRange = 460;";
        case 9: return "const uint Arms = 3;";
        case 11: return "component Stream { float beat; float length; uint arm; }";
        case 12: return "component Reach { float2 head; float stretch; }";
        case 13: return "event Locked { Entity stream; uint arm; }";
        case 15: return "prefab StreamPath { Stream; Reach; DrawRect; DrawOrder(4); }";
        case 17: return "/// Starts every stream whose first beat is in the window.";
        case 18: return "void StartStreams(Entity e, in Stream s, !Active)";
        case 19: return "{";
        case 20: return "    if (s.beat > Song.beat + Song.window) return;";
        case 21: return "    cmd.Add(e, Active);";
        case 22: return "    Play.streams++;";
        case 23: return "}";
        case 25: return "/// Locks an arm onto a head in range, and stretches it.";
        case 26: return "void HoldStreams(Entity e, in Stream s, ref Reach r, Active)";
        case 27: return "{";
        case 28: return "    float distance = length(r.head - Character.position);";
        case 29: return "    if (distance > SnapRange) {";
        case 30: return "        cmd.Remove(e, Active);";
        case 31: return "        return;";
        case 32: return "    }";
        case 33: return "    r.stretch = smoothstep(LockRange, SnapRange, distance);";
        case 34: return "    if (distance > LockRange || armBusy(s.arm)) return;";
        case 35: return "    setArm(s.arm, e);";
        case 36: return "    cmd.Emit(Locked(e, s.arm));";
        case 37: return "}";
        case 39: return "/// Moves the notes along the path to the tip of the arm.";
        case 40: return "void MoveNotes(ref DrawRect r, in Note n, in Stream s)";
        case 41: return "{";
        case 42: return "    float ahead = (n.beat - Song.beat) / Song.window;";
        case 43: return "    float2 at = route.pointAt(s.beat + ahead * s.length);";
        case 44: return "    r.rect = float4(at - NoteRadius, NoteSize, NoteSize);";
        case 45: return "}";
        case 47: return "colour StreamLook(in Stream s, in Reach r, Pixel px)";
        case 48: return "{";
        case 49: return "    float line = route.coverage(px.local, 2 + 3 * r.stretch);";
        case 50: return "    return float4(armColour(s.arm, r.stretch), line);";
    }
    return "";
}

/// A kit role for each character of the entity's Text, four bits each.
public component Syntax { uint4 roles[2]; }
prefab CodeText : ui.Widget { ui.CustomDraw; Syntax; }

bool isLetter(uint c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'; }

/// The first four characters of a word in one number, to know the keywords by.
uint wordKey(Characters s, uint from, uint to)
{
    uint key = 0;
    for (uint i = 0; i < 4; i++) key = key << 8 | (from + i < to ? s.points[from + i] : 0);
    return key;
}

uint roleOfWord(Characters s, uint from, uint to)
{
    static const uint keywords[17] = {
        0x6D6F6475, 0x7573696E, 0x61730000, 0x636F6E73, 0x666C6F61, 0x75696E74, 0x636F6D70, 0x6576656E, 0x70726566,   // modu(le) usin(g) as cons(t) floa(t) uint comp(onent) even(t) pref(ab)
        0x766F6964, 0x696E0000, 0x72656600, 0x69660000, 0x72657475, 0x636F6C6F, 0x636D6400, 0x666F7200                // void in ref if retu(rn) colo(ur) cmd for
    };
    uint first = s.points[from], key = wordKey(s, from, to);
    if (first >= '0' && first <= '9') return kit.Number;
    bool called = to < s.count && s.points[to] == '(';
    if (key == 0x666C6F61 || !called) for (uint k = 0; k < 17; k++) if (keywords[k] == key) return kit.Keyword;
    if (key == 0x69660000) return kit.Keyword;
    if (called) return kit.Function;
    return first >= 'A' && first <= 'Z' ? kit.TypeName : kit.Plain;
}

Syntax syntaxOf(Characters s)
{
    Syntax result = {};
    for (uint i = 0; i < s.count;) {
        uint end = i + 1, role = kit.Punctuation;
        if (s.points[i] == '/' && i + 1 < s.count && s.points[i + 1] == '/') { end = s.count; role = kit.Comment; }
        else if (isLetter(s.points[i])) {
            while (end < s.count && isLetter(s.points[end])) end++;
            role = roleOfWord(s, i, end);
        }
        for (; i < end; i++) result.roles[i >> 5][(i >> 3) & 3] |= role << ((i & 7) * 4);
    }
    return result;
}

/// Adds a line of any code, in colour.
public Entity codeWords(Entity parent, Characters s, float size, float height)
{
    return cmd.SpawnChild(parent, CodeText, syntaxOf(s), makeText(s, size, TextLeft, Mono), ui.Style(ThemeNone, ThemeNone, 0), ui.Box(float2(0, height)));
}

/// Adds a line of the source. `opacity` below 1 dims it.
public Entity codeText(Entity parent, uint i, float size, float height, float opacity = 1)
{
    Characters s = sourceLine(i);
    Text t = makeText(s, size, TextLeft, Mono);
    t.colour.a = opacity;
    return cmd.SpawnChild(parent, CodeText, syntaxOf(s), t, ui.Style(ThemeNone, ThemeNone, 0), ui.Box(float2(0, height)));
}

/// Adds lines `first` to `last` of the source to a column, each with its number. `current` is the line the caret is on. Lines
/// outside `litFirst` to `litLast` are dimmed.
public void codeLines(Entity parent, uint first, uint last, float size, float height, float gutter, uint current, uint highlight, uint litFirst = 0, uint litLast = 1000)
{
    for (uint i = first; i <= last; i++) {
        Entity line = kit.row(parent, float2(0, height), float2(0, 0), 0, i == current ? highlight : ThemeNone);
        Text number = makeText("", size - 1, TextRight, Mono);
        textAdd(number, i + 1);
        cmd.SpawnChild(line, ui.Label, number, ui.Style(ThemeNone, i == current ? ThemeText : ThemeTextMuted, 0), ui.Box(float2(gutter, height)));
        kit.gap(line, 24, 0);
        codeText(line, i, size, height, i >= litFirst && i <= litLast ? 1 : 0.45);
    }
}

colour CodeLook(in Syntax syntax, in Text t, in ui.Box b, CodeText, Pixel px)
{
    float2 at = b.rect.xy + 0.5 * b.rect.zw + px.local;
    uint i = uint(clamp((at.x - b.rect.x) / (TextAdvance * t.size / TextEm), 0, 63));
    float4 c = kit.Palette.syntax[(syntax.roles[i >> 5][(i >> 3) & 3] >> ((i & 7) * 4)) & 15];
    c.a *= t.colour.a * textCoverage(t, b.rect, at);
    return c;
}
