module mockups.manual;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;
using mockups.kit as kit;
using mockups.source as source;
using mockups.folio as folio;

// Folio's Manual. It opens at whatever the caret is in, and a page has three parts, always in the same places: where you are in
// the book, the page with an example that runs beside its code, and the same thing in your own project. The errors are the
// compiler's own words. Finding takes what you want to do, and answers with code before it lists pages.
//
// The examples' code compiles; the pictures beside them are drawn here.

const float Narrow = 272, Wide = 880, Right = 576, Gutter = 32;
const float Body = 15, Small = 13, Reading = 17;

singleton ManualParts { Entity left; Entity centre; Entity right; }

public void BuildPage() { BuildColumns(); BuildContents(); BuildSystems(); BuildYours(); }
public void BuildFind() { BuildColumns(); BuildScope(); BuildAnswer(); BuildFound(); }

void BuildColumns()
{
    Entity main = folio.addPage(5);
    ManualParts.left = kit.column(main, float2(Narrow, 0), float2(0, 32), 0);
    ManualParts.centre = kit.column(main, float2(Wide, 0), float2(0, 32), 0);
    ManualParts.right = kit.column(main, float2(Right, 0), float2(0, 32), 0);
}

// ── Parts of a page ──

void addLine(Entity parent, Characters words, float size, float height, uint colour = ThemeText, uint face = Sans)
{
    cmd.SpawnChild(parent, ui.Label, ui.Style(ThemeNone, colour, 0), ui.Box(float2(0, height)), makeText(words, size, TextLeft, face));
}

/// A line longer than the 64 characters a Text holds, in two parts. The first ends in its space.
void addLongLine(Entity parent, Characters first, Characters second, float size, float height, uint colour = ThemeText)
{
    Entity line = kit.row(parent, float2(0, height), float2(0, 0), 0);
    kit.words(line, first, size, colour);
    kit.words(line, second, size, colour);
}

void addChapter(Entity parent, Characters name, bool selected = false)
{
    Entity item = kit.row(parent, float2(0, 28), float2(0, 0), 0);
    kit.words(item, name, Body, selected ? ThemeAccent : ThemeText, selected ? SansSemibold : Sans);
}

/// A ruled line: code, then what it means.
void addMeaning(Entity parent, Characters code, float width, Characters meaning)
{
    Entity item = kit.row(parent, float2(0, 30), float2(0, 0), 0);
    kit.edge(item, ui.Bottom);
    Entity left = kit.column(item, float2(width, 0), float2(0, 0), 0);
    source.codeWords(left, code, 14, 22);
    kit.words(item, meaning, Body, ThemeText);
}

/// A ruled line of the reader's own project: a name, what is true of it, and where it is.
void addPlace(Entity parent, Characters name, Characters what, Characters place)
{
    Entity item = kit.row(parent, float2(0, 30), float2(0, 0), 0);
    kit.edge(item, ui.Bottom);
    kit.wordsIn(item, name, 128, TextLeft, Body, ThemeAccent, SansSemibold);
    Entity label = kit.words(item, what, Body, ThemeText);
    kit.grow(label);
    kit.words(item, place, Small, ThemeTextMuted);
}

// ── The running examples ──

component Example { uint kind; }
const uint Falling = 0, Following = 1;
prefab ExampleBox : ui.Widget { ui.CustomDraw; Example; }

float3 ink(uint role) { return Theme.colours[role].rgb; }

colour ExampleLook(in Example x, in ui.Box b, ExampleBox, Pixel px)
{
    float2 size = b.rect.zw, p = px.local + 0.5 * size;
    float3 c = float3(0.075, 0.085, 0.15);
    if (x.kind == Falling) {
        for (uint i = 0; i < 6; i++) {
            float speed = 0.6 + 0.45 * float((i * 5) % 6), across = size.x * (float(i) + 0.5) / 6;
            float down = fmod(60 * speed * (time + 3) + 47 * float(i), size.y + 40) - 20;
            float3 tint = i % 3 == 0 ? float3(1.00, 0.72, 0.42) : i % 3 == 1 ? float3(0.45, 0.88, 0.92) : float3(0.98, 0.52, 0.62);
            float above = down - p.y, trail = abs(p.x - across) < 5 && above > 0 ? exp(-above / (22 * speed)) : 0;
            c += tint * 0.30 * trail;
            c = lerp(c, tint, ui.boxCoverage(p - float2(across, down), float2(26, 26), 5));
        }
    } else {
        for (int k = 14; k >= 0; k--) {
            float t = time - 0.06 * float(k);
            float2 to = 0.5 * size + float2(0.32 * size.x * sin(t * 0.9 + 0.8), 0.28 * size.y * sin(t * 1.8 + 1.2));
            float2 from = 0.5 * size + float2(0.29 * size.x * sin((t - 0.33) * 0.9 + 0.8), 0.24 * size.y * sin((t - 0.33) * 1.8 + 1.2));
            float old = 1 - float(k) / 15;
            c = lerp(c, float3(0.45, 0.88, 0.92), saturate(13.5 - length(p - from)) * old * old * (k == 0 ? 1 : 0.35));
            if (k == 0) c = lerp(c, float3(1, 1, 1), saturate(9.5 - length(p - to)));
        }
    }
    return float4(c, 1);
}

/// Code on the left and what it does on the right, with a line of controls below.
Entity addExample(Entity parent, float2 picture, uint kind, Characters caption)
{
    Entity both = kit.row(parent, float2(0, 0), float2(0, 0), 0, ThemeInset, 0, ui.Stretch);
    Entity code = kit.column(both, float2(0, 0), float2(20, 14), 0);
    kit.grow(code);
    Entity side = kit.column(both, float2(picture.x, 0), float2(0, 0), 0);
    cmd.SpawnChild(side, ExampleBox, Example(kind), ui.Box(picture));
    Entity bar = kit.row(parent, float2(0, 44), float2(0, 0), 20);
    icons.addIcon(bar, icons.Shape::Pause, 16, ThemeText);
    icons.addIcon(bar, icons.Shape::Restart, 16, ThemeText);
    kit.words(bar, caption, Body, ThemeTextDim);
    kit.space(bar);
    kit.words(bar, "Copy", Body, ThemeTextDim);
    kit.words(bar, "Put in streams.xs", Body, ThemeTextBright, SansSemibold);
    return code;
}

// ── A page: Systems ──

/// The book's contents, in the order to read it.
void BuildContents()
{
    Entity left = ManualParts.left;
    Entity field = kit.row(left, float2(0, 34), float2(0, 0), 10, ThemeNone, 0, 0.5);
    kit.edge(field, ui.Bottom, ThemeEdge);
    icons.addIcon(field, icons.Shape::Search, 15, ThemeTextDim);
    kit.words(field, "What do you want to do?", Body, ThemeTextMuted);
    kit.gap(left, 0, 24);
    folio.addHeading(left, "The language", "");
    kit.gap(left, 0, 4);
    addChapter(left, "Your first program");
    addChapter(left, "Entities and components");
    addChapter(left, "Systems", true);
    addChapter(left, "Prefabs");
    addChapter(left, "The frame");
    addChapter(left, "Drawing with looks");
    addChapter(left, "Commands and events");
    addChapter(left, "Singletons");
    kit.gap(left, 0, 20);
    folio.addHeading(left, "How do I", "");
    kit.gap(left, 0, 4);
    addChapter(left, "Move something");
    addChapter(left, "Read the keys and the mouse");
    addChapter(left, "Keep time with the music");
    addChapter(left, "Draw words");
    addChapter(left, "Build a menu");
    addChapter(left, "Find out what is slow");
    kit.gap(left, 0, 20);
    folio.addHeading(left, "Every name", "");
    kit.gap(left, 0, 4);
    addChapter(left, "engine");
    addChapter(left, "render");
    addChapter(left, "ui");
}

void BuildSystems()
{
    Entity page = ManualParts.centre;
    kit.words(page, "Systems", 48, ThemeTextBright, SansLight);
    addLongLine(page, "A system is a function that runs once for every entity that ", "has what it asks for.", Reading, 28);
    addLongLine(page, "You never write the loop, and you never say which entities. ", "The parameters say it.", Reading, 28, ThemeTextDim);
    kit.gap(page, 0, 20);

    Entity code = addExample(page, float2(400, 250), Falling, "Running on six entities. Drag the 60, or type in the code.");
    source.codeWords(code, "component Speed { float value; }", 14, 22);
    source.codeWords(code, "", 14, 22);
    source.codeWords(code, "void Fall(ref DrawRect r, in Speed s)", 14, 22);
    source.codeWords(code, "{", 14, 22);
    Entity number = kit.row(code, float2(0, 22), float2(0, 0), 0);
    source.codeWords(number, "    r.rect.y += ", 14, 22);
    Entity handle = kit.row(number, float2(0, 22), float2(0, 0), 0);
    kit.edge(handle, ui.Bottom, ThemeAccent, 2);
    source.codeWords(handle, "60", 14, 22);
    source.codeWords(number, " * s.value * dt;", 14, 22);
    source.codeWords(code, "}", 14, 22);
    source.codeWords(code, "", 14, 22);
    source.codeWords(code, "void Frame()", 14, 22);
    source.codeWords(code, "{", 14, 22);
    source.codeWords(code, "    Fall();", 14, 22);
    kit.gap(page, 0, 16);

    folio.addHeading(page, "What a system can ask for", "");
    addMeaning(page, "in Speed s", 200, "Entities that have a Speed. You can read it.");
    addMeaning(page, "ref Speed s", 200, "The same, and you can change it.");
    addMeaning(page, "Frozen", 200, "Only entities that are Frozen.");
    addMeaning(page, "!Frozen", 200, "Only entities that are not.");
    addMeaning(page, "Entity e", 200, "The entity itself, to delete it or give it something.");
    addMeaning(page, "()", 200, "Nothing, so it runs once a frame.");
    addMeaning(page, "Hit[] hits", 200, "Only entities that were Hit this frame, with every Hit.");
    kit.gap(page, 0, 24);

    folio.addHeading(page, "When it goes wrong", "");
    kit.gap(page, 0, 8);
    addLine(page, "“Fall is shaped like a system but no list calls it”", Body, 24, ThemeAccent, SansSemibold);
    addLongLine(page, "Nothing runs unless the frame says so. Write Fall(); inside ", "Frame().", Body, 24);
    kit.gap(page, 0, 8);
    addLine(page, "“r is only read, so what is written to it is lost”", Body, 24, ThemeAccent, SansSemibold);
    addLongLine(page, "You asked for in DrawRect r. To change it, ask for ref ", "DrawRect r.", Body, 24);
}

/// The same thing in the reader's own project, starting with the function the caret was in.
void BuildYours()
{
    Entity side = ManualParts.right;
    folio.addHeading(side, "In your code", "streams.xs, line 27");
    kit.gap(side, 0, 14);
    source.codeWords(side, "void HoldStreams(Entity e, in Stream s, ref Reach r, Active)", 14, 22);
    kit.gap(side, 0, 10);
    addLine(side, "For every entity that is Active and has a Stream and a Reach:", Reading, 27);
    addLine(side, "read its Stream and change its Reach. The entity itself is e.", Reading, 27);
    kit.gap(side, 0, 14);
    addMeaning(side, "Entity e", 160, "To give it commands: line 31 stops it");
    addMeaning(side, "in Stream s", 160, "Its beat, length and arm");
    addMeaning(side, "ref Reach r", 160, "Its head, and the stretch you set on line 34");
    addMeaning(side, "Active", 160, "Given by StartStreams, on line 22");
    kit.gap(side, 0, 28);

    folio.addHeading(side, "Right now", "Frame 1,099");
    folio.addEntry(side, "Runs on", makeText("3 of your 6 streams", Body, TextRight), false, true);
    folio.addEntry(side, "Takes", makeText("0.09 ms of 4.17", Body, TextRight), false, true);
    folio.addEntry(side, "Called by", makeText("Frame, fourth of 11", Body, TextRight), false, true);
    kit.gap(side, 0, 28);

    folio.addHeading(side, "Your other systems like it", "");
    addPlace(side, "StartStreams", "Streams that are not Active", "line 19");
    addPlace(side, "MoveNotes", "Reads two things, changes one", "line 41");
    kit.gap(side, 0, 28);

    folio.addHeading(side, "Read next", "");
    kit.gap(side, 0, 8);
    addLine(side, "Commands and events", Reading, 26, ThemeTextBright, SansSemibold);
    addLine(side, "You use cmd.Remove and cmd.Emit here. This is when they happen.", Body, 24, ThemeTextDim);
    kit.gap(side, 0, 10);
    addLine(side, "The frame", Reading, 26, ThemeTextBright, SansSemibold);
    addLine(side, "Why the warning on line 29 goes away if you move one call.", Body, 24, ThemeTextDim);
}

// ── Finding something ──


void BuildScope()
{
    Entity left = ManualParts.left;
    folio.addHeading(left, "Found", "");
    kit.gap(left, 0, 4);
    folio.addEntry(left, "Everything", makeText("12", Small, TextRight), true, false);
    folio.addEntry(left, "How do I", makeText("3", Small, TextRight), false, false);
    folio.addEntry(left, "The language", makeText("2", Small, TextRight), false, false);
    folio.addEntry(left, "Every name", makeText("4", Small, TextRight), false, false);
    folio.addEntry(left, "Your project", makeText("3", Small, TextRight), false, false);
    kit.gap(left, 0, 24);
    folio.addHeading(left, "You looked for", "");
    kit.gap(left, 0, 4);
    addChapter(left, "stop when something is hit");
    addChapter(left, "smoothstep");
    addChapter(left, "why is my system not running");
}

void BuildAnswer()
{
    Entity page = ManualParts.centre;
    Entity query = kit.row(page, float2(0, 64), float2(0, 0), 2, ThemeNone, 0, 0.5);
    kit.edge(query, ui.Bottom, ThemeEdge);
    kit.words(query, "make something follow the player", 40, ThemeTextBright, SansLight);
    kit.rule(query, 2, 40, ThemeAccent);
    kit.space(query);
    icons.addIcon(query, icons.Shape::Close, 18, ThemeTextDim);
    kit.gap(page, 0, 24);

    kit.words(page, "Follow something", 24, ThemeTextBright, SansSemibold);
    kit.gap(page, 0, 4);
    addLongLine(page, "Each frame, go part of the way there. Far away it hurries, ", "and close by it slows down.", Reading, 28);
    kit.gap(page, 0, 16);
    Entity code = addExample(page, float2(380, 182), Following, "Running. White is the player.");
    source.codeWords(code, "component Follower { float speed; }", 14, 22);
    source.codeWords(code, "", 14, 22);
    source.codeWords(code, "void Follow(ref DrawRect r, in Follower f)", 14, 22);
    source.codeWords(code, "{", 14, 22);
    source.codeWords(code, "    float2 to = Character.position - 0.5 * r.rect.zw;", 14, 22);
    source.codeWords(code, "    r.rect.xy = lerp(r.rect.xy, to, f.speed * dt);", 14, 22);
    source.codeWords(code, "}", 14, 22);
    kit.gap(page, 0, 24);

    folio.addHeading(page, "Pages", "");
    addResult(page, "Move something", "Add to its place each frame, at any frame rate.", "How do I");
    addResult(page, "Follow a path", "Notes on a curve, and how far along it they are.", "How do I");
    addResult(page, "Systems", "Runs once for every entity that has what it asks for.", "The language");
    addResult(page, "Singletons", "One of a kind, like Character, reached by its name.", "The language");
}

void addResult(Entity parent, Characters name, Characters what, Characters shelf)
{
    Entity item = kit.row(parent, float2(0, 40), float2(0, 0), 0);
    kit.edge(item, ui.Bottom);
    kit.wordsIn(item, name, 200, TextLeft, Reading, ThemeTextBright, SansSemibold);
    Entity label = kit.words(item, what, Body, ThemeText);
    kit.grow(label);
    kit.words(item, shelf, Small, ThemeTextMuted);
}

void BuildFound()
{
    Entity side = ManualParts.right;
    kit.gap(side, 0, 36);
    folio.addHeading(side, "You already do this", "");
    kit.gap(side, 0, 14);
    source.codeWords(side, "void MoveCamera(ref View v)", 14, 22);
    kit.gap(side, 0, 8);
    addLine(side, "Your camera follows Character in camera.xs, line 24.", Reading, 27);
    addLine(side, "Open it, or copy how it does it.", Reading, 27, ThemeTextDim);
    kit.gap(side, 0, 28);
    folio.addHeading(side, "Where Character is used", "");
    addPlace(side, "MoveCharacter", "Changes its position", "dash.xs");
    addPlace(side, "HoldStreams", "Reads its position", "streams.xs, line 29");
    kit.gap(side, 0, 12);
    addLine(side, "Call Follow after MoveCharacter in Frame, or it will be", Body, 24, ThemeText);
    addLine(side, "a frame behind, as HoldStreams is now.", Body, 24, ThemeText);
    kit.gap(side, 0, 28);
    folio.addHeading(side, "Names", "");
    addMeaning(side, "lerp(a, b, t)", 200, "Part of the way from a to b");
    addMeaning(side, "dt", 200, "Seconds since the last frame");
    addMeaning(side, "DrawRect", 200, "Where on the screen it is drawn");
    addMeaning(side, "float2", 200, "Two numbers, like a place: x and y");
}
