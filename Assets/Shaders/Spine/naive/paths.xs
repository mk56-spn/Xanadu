module naive.paths;
using engine.input as input;
using engine.text as text;

// Fills closed paths that cross themselves. Start turns each path into a mesh once, for each fill rule, and the mesh keeps the
// curves, so it is as sharp at 100 times the size.
//
// A path is cut into arcs that only rise in y. Every arc end and every crossing is an event; between two events arcs neither
// start, end nor cross, so sorting them by x and adding up their directions says which gaps are filled. A filled gap, joined
// upwards for as long as the same two arcs bound it, is a Cell: a left arc, a right arc, and the heights it runs between.
//
// Cells never overlap, so a pixel's coverage is the sum of its area inside each. They are added up in a target of their own
// (blending "over" would leave a seam where two cells share a pixel) and that is drawn on the screen.
//
// Keys 1 to 4: all paths, zoom on a crossing, zoom on an edge, a crowd.

const uint Paths = 6, Shapes = 12;     // a shape is a path under one rule: path * 2 + rule
const uint NonZero = 0, EvenOdd = 1;
const uint MostArcs = 128, MostEvents = 1024, MostSpans = 32, MostCells = 1024;   // of one path
const uint Rows = 2;                   // pieces an edge is taken as straight in, across one pixel
const float Tau = 6.2831853;

enum Scene : uint { Gallery, Crossing, Edge, Crowd }
const Scene FirstScene = Scene.Gallery;
const uint Copies = 4096;
const float HeldZoom = 0;              // pixels a unit the zooms stay at; 0 goes in and out

/// A quadratic curve with a.y < c.y that never falls between them. A line has b halfway.
struct Arc { float2 a; float2 b; float2 c; };
struct Piece { Arc arc; int winding; };
struct Cell { Arc left; Arc right; float low; float high; };

pool Buffer pieces { type: Piece, rows: 768 };
pool Buffer events { type: float, rows: 6144 };
pool Buffer sorted { type: float, rows: 6144 };
pool Buffer spans { type: uint, rows: 393216 };      // for each shape, each slab between two events: left arc + 1, right arc << 16
pool Buffer cells { type: Cell, rows: 12288 };
pool Surface coverage[1] { format: rgba16f, size: screen, life: one_frame };

singleton Built { uint pieces[6]; uint events[6]; uint cells[12]; }
singleton Show { Scene scene = FirstScene; bool changed = true; }

component Shape { uint index; }
component Home { float2 centre; float scale; float turnSpeed; }
component Place { float2 centre; float scale; float2 turn; }    // on the target: pixels, pixels a unit, cos and sin
component Hue { float3 colour; }

Target coverageTarget() { Target t = {}; t.target = coverage.claim(); return t; }
prefab Filled { Shape; Home; Place; Hue; coverageTarget(); }
prefab Label : text.TextLine { DrawOrder(2); }
prefab Screen { FillsTarget; DrawOrder(0); }
singleton Sheet : Screen { }

void Start()
{
    DrawPaths();
    AddEnds();
    AddCrossings();
    SortEvents();
    FillSlabs();
    JoinCells();
}

void Frame()
{
    PickScene();
    if (Show.changed) {
        ClearShapes();
        ClearLabels();
        SpawnShapes();
    }
    PlaceShapes();
    text.Layout();
}

// ── The paths ──

struct Pen { uint path; uint count; float2 start; float2 at; };

void addRising(inout Pen pen, float2 a, float2 b, float2 c)
{
    if (a.y == c.y || pen.count == MostArcs) return;       // a level edge bounds nothing: the cells' heights do
    bool up = a.y < c.y;
    Piece p;
    p.arc.a = up ? a : c;
    p.arc.c = up ? c : a;
    p.arc.b = float2(b.x, clamp(b.y, p.arc.a.y, p.arc.c.y));
    p.winding = up ? 1 : -1;
    pieces[pen.path * MostArcs + pen.count++] = p;
}

void moveTo(inout Pen pen, float2 p) { pen.start = p; pen.at = p; }

void quadTo(inout Pen pen, float2 b, float2 c)
{
    float2 a = pen.at;
    float t = (a.y - b.y) / (a.y - 2 * b.y + c.y);          // where it turns round in y
    if (t > 0 && t < 1) {
        float2 ab = lerp(a, b, t), bc = lerp(b, c, t), top = lerp(ab, bc, t);
        addRising(pen, a, float2(ab.x, top.y), top);
        addRising(pen, top, float2(bc.x, top.y), c);
    }
    else addRising(pen, a, b, c);
    pen.at = c;
}

void lineTo(inout Pen pen, float2 p) { addRising(pen, pen.at, (pen.at + p) * 0.5, p); pen.at = p; }

/// A cubic, as 16 quadratics: the one place a curve is not kept exactly. Zoomed in far enough, a cusp turns out to be a tiny loop.
void cubicTo(inout Pen pen, float2 b, float2 c, float2 d)
{
    float2 a = pen.at;
    for (uint i = 0; i < 16; i++) {
        float t = i / 16.0, u = (i + 1) / 16.0, k = 1.0 / 48;
        float2 from = pen.at, to = cubicAt(a, b, c, d, u);
        float2 leaving = from + k * cubicSlope(a, b, c, d, t), arriving = to - k * cubicSlope(a, b, c, d, u);
        quadTo(pen, (3 * (leaving + arriving) - from - to) / 4, to);
    }
}

float2 cubicAt(float2 a, float2 b, float2 c, float2 d, float t)
{
    float s = 1 - t;
    return s * s * s * a + 3 * s * s * t * b + 3 * s * t * t * c + t * t * t * d;
}

float2 cubicSlope(float2 a, float2 b, float2 c, float2 d, float t)
{
    float s = 1 - t;
    return 3 * (s * s * (b - a) + 2 * s * t * (c - b) + t * t * (d - c));
}

void close(inout Pen pen) { if (any(pen.at != pen.start)) lineTo(pen, pen.start); }

float2 around(float turns) { return float2(sin(turns * Tau), -cos(turns * Tau)); }

/// A smooth loop pulled towards `count` points on a circle, each `step` places on from the last.
void loopRound(inout Pen pen, float2 centre, float radius, uint count, int step)
{
    float each = float(step) / count;
    moveTo(pen, centre + radius * 0.5 * (around(-each) + around(0)));
    for (uint i = 0; i < count; i++)
        quadTo(pen, centre + radius * around(i * each), centre + radius * 0.5 * (around(i * each) + around((i + 1) * each)));
    close(pen);
}

void starRound(inout Pen pen, float2 centre, float radius, uint count, int step)
{
    moveTo(pen, centre + radius * around(0));
    for (uint i = 1; i < count; i++) lineTo(pen, centre + radius * around(i * float(step) / count));
    close(pen);
}

[Threads(Paths)]
void DrawPaths(uint path)
{
    Pen pen = {};
    pen.path = path;
    switch (path) {
        case 0:                                             // a pentagram
            starRound(pen, 0, 0.95, 5, 2);
            break;
        case 1:                                             // a figure of eight
            moveTo(pen, 0);
            cubicTo(pen, float2(1.25, 1.3), float2(1.25, -1.3), 0);
            cubicTo(pen, float2(-1.25, 1.3), float2(-1.25, -1.3), 0);
            break;
        case 2:                                             // curved loops: 11 of them, 33 crossings
            loopRound(pen, 0, 1.6, 11, 4);
            break;
        case 3:                                             // holes, and contours over each other
            loopRound(pen, float2(-0.2, -0.15), 0.8, 9, 1);
            loopRound(pen, float2(-0.35, -0.3), 0.3, 7, -1);     // the other way round: a hole under both rules
            loopRound(pen, float2(0.1, 0.05), 0.28, 7, 1);       // the same way round: a hole under even-odd only
            loopRound(pen, float2(0.4, 0.35), 0.6, 9, 1);
            moveTo(pen, float2(-0.7, 0.3));
            lineTo(pen, float2(0.3, 0.3));
            lineTo(pen, float2(0.3, 0.8));
            lineTo(pen, float2(-0.7, 0.8));
            close(pen);
            break;
        case 4:                                             // nasty
            moveTo(pen, float2(-0.9, 0.1));                 // two cusps
            cubicTo(pen, float2(0.9, -1.3), float2(-0.9, -1.3), float2(0.9, 0.1));
            cubicTo(pen, float2(-0.9, -0.7), float2(0.9, -0.7), float2(-0.9, 0.1));
            moveTo(pen, float2(-0.9, 0.25));                // edges 0.0005 apart, that cross
            lineTo(pen, float2(0.9, 0.45));
            lineTo(pen, float2(0.9, 0.4505));
            lineTo(pen, float2(-0.9, 0.2495));
            close(pen);
            moveTo(pen, float2(-0.8, 0.5));                 // a triangle whose edge runs out, back over itself, and on
            lineTo(pen, float2(0.8, 0.7));
            lineTo(pen, float2(-0.4, 0.55));
            lineTo(pen, float2(0.4, 0.65));
            lineTo(pen, float2(0, 0.95));
            close(pen);
            loopRound(pen, float2(0, 0.62), 0.16, 5, 1);    // the same loop twice
            loopRound(pen, float2(0, 0.62), 0.16, 5, 1);
            break;
        case 5:                                             // a scribble
            moveTo(pen, float2(0, 0));
            for (uint i = 1; i <= 36; i++) {
                float2 b = frac(float2(i * 0.754877, i * i * 0.569840)) * 2 - 1, c = frac(float2(i * i * 0.381966, i * 0.618034)) * 2 - 1;
                quadTo(pen, b, i == 36 ? float2(0, 0) : c * 0.95);
            }
            break;
    }
    Built.pieces[path] = pen.count;
}

// ── From arcs to cells ──

/// How far along `q` (0 to 1) it is at height `y`. The root is taken from whichever end of the arc is flatter, where
/// rounding would show.
float alongAt(Arc q, float y)
{
    y = clamp(y, q.a.y, q.c.y);
    float bend = q.a.y - 2 * q.b.y + q.c.y, first = q.b.y - q.a.y, last = q.c.y - q.b.y;
    float root = sqrt(max(last < first ? last * last - bend * (q.c.y - y) : first * first + bend * (y - q.a.y), 0));
    return saturate((y - q.a.y) / max(first + root, 1e-20));
}

float2 pointAt(Arc q, float t) { return lerp(lerp(q.a, q.b, t), lerp(q.b, q.c, t), t); }
float acrossAt(Arc q, float y) { return pointAt(q, alongAt(q, y)).x; }

void addEvent(uint path, float y)
{
    uint n = Built.events[path]++;
    if (n < MostEvents) events[path * MostEvents + n] = y;
}

[Threads(Paths * MostArcs)]
void AddEnds(uint i)
{
    uint path = i / MostArcs;
    if (i % MostArcs >= Built.pieces[path]) return;
    addEvent(path, pieces[i].arc.a.y);
    addEvent(path, pieces[i].arc.c.y);
}

/// Every pair of arcs: samples how far apart they are, closer together near the ends, and halves in on each change of sign.
[Threads(Paths * MostArcs * MostArcs)]
void AddCrossings(uint i)
{
    uint path = i / (MostArcs * MostArcs), one = i / MostArcs % MostArcs, two = i % MostArcs;
    if (one >= two || two >= Built.pieces[path]) return;
    Arc p = pieces[path * MostArcs + one].arc, q = pieces[path * MostArcs + two].arc;
    float low = max(p.a.y, q.a.y), high = min(p.c.y, q.c.y);
    if (low >= high) return;
    if (max(p.a.x, max(p.b.x, p.c.x)) < min(q.a.x, min(q.b.x, q.c.x)) || max(q.a.x, max(q.b.x, q.c.x)) < min(p.a.x, min(p.b.x, p.c.x))) return;
    float before = 0, beforeY = low;
    for (uint k = 0; k <= 16; k++) {
        float y = lerp(low, high, 0.5 - 0.5 * cos(k * Tau / 32));
        float apart = acrossAt(p, y) - acrossAt(q, y);
        if (abs(apart) < 1e-6) continue;                    // touching, or rounding on arcs that run together
        if (apart * before < 0) {
            float from = beforeY, to = y;
            for (uint n = 0; n < 24; n++) {
                float middle = (from + to) * 0.5;
                if ((acrossAt(p, middle) - acrossAt(q, middle)) * before > 0) from = middle;
                else to = middle;
            }
            addEvent(path, (from + to) * 0.5);
        }
        before = apart;
        beforeY = y;
    }
}

uint eventCount(uint path) { return min(Built.events[path], MostEvents); }

[Threads(Paths * MostEvents)]
void SortEvents(uint i)
{
    uint path = i / MostEvents, n = eventCount(path), first = path * MostEvents, me = i - first;
    if (me >= n) return;
    float y = events[i];
    uint rank = 0;
    for (uint k = 0; k < n; k++) {
        float other = events[first + k];
        if (other < y || (other == y && k < me)) rank++;
    }
    sorted[first + rank] = y;
}

/// Whether slab `slab` of a path, from one event to the next, has any height: joined arcs end and start at the same one.
bool slabIsOpen(uint path, uint slab) { return sorted[path * MostEvents + slab + 1] - sorted[path * MostEvents + slab] > 1e-7; }

[Threads(Shapes * MostEvents)]
void FillSlabs(uint i)
{
    uint shape = i / MostEvents, slab = i % MostEvents, path = shape / 2, rule = shape & 1;
    uint found = 0;
    if (slab + 1 < eventCount(path) && slabIsOpen(path, slab)) {
        float y = (sorted[path * MostEvents + slab] + sorted[path * MostEvents + slab + 1]) * 0.5;
        uint arcs[64];
        float xs[64];
        uint n = 0;
        for (uint k = 0; k < Built.pieces[path]; k++) {
            Arc q = pieces[path * MostArcs + k].arc;
            if (y <= q.a.y || y >= q.c.y || n == 64) continue;
            float x = acrossAt(q, y);
            uint at = n++;
            for (; at > 0 && xs[at - 1] > x; at--) { xs[at] = xs[at - 1]; arcs[at] = arcs[at - 1]; }
            xs[at] = x;
            arcs[at] = k;
        }
        int winding = 0;
        uint left = 0;
        bool inside = false;
        for (uint k = 0; k < n; k++) {
            winding += pieces[path * MostArcs + arcs[k]].winding;
            bool now = rule == NonZero ? winding != 0 : (winding & 1) != 0;
            if (now && !inside) left = arcs[k];
            if (!now && inside && found < MostSpans) spans[i * MostSpans + found++] = (left + 1) | (arcs[k] << 16);
            inside = now;
        }
    }
    for (; found < MostSpans; found++) spans[i * MostSpans + found] = 0;
}

bool slabHas(uint shape, uint slab, uint span)
{
    uint first = (shape * MostEvents + slab) * MostSpans;
    for (uint k = 0; k < MostSpans && spans[first + k] != 0; k++)
        if (spans[first + k] == span) return true;
    return false;
}

/// The lowest slab of each run of the same span makes the run a cell.
[Threads(Shapes * MostEvents * MostSpans)]
void JoinCells(uint i)
{
    uint span = spans[i];
    if (span == 0) return;
    uint shape = i / (MostEvents * MostSpans), slab = i / MostSpans % MostEvents, path = shape / 2;
    uint below = slab;
    while (below > 0 && !slabIsOpen(path, below - 1)) below--;
    if (below > 0 && slabHas(shape, below - 1, span)) return;
    uint top = slab;
    for (uint k = slab + 1; k + 1 < eventCount(path); k++) {
        if (!slabIsOpen(path, k)) continue;
        if (!slabHas(shape, k, span)) break;
        top = k;
    }
    uint n = Built.cells[shape]++;
    if (n >= MostCells) return;
    Cell c;
    c.left = pieces[path * MostArcs + (span & 0xFFFF) - 1].arc;
    c.right = pieces[path * MostArcs + (span >> 16)].arc;
    c.low = sorted[path * MostEvents + slab];
    c.high = sorted[path * MostEvents + top + 1];
    cells[shape * MostCells + n] = c;
}

// ── The show ──

void PickScene()
{
    for (uint i = 0; i < 4; i++)
        if (input.keyPressed(input.Key1 + i)) { Show.scene = Scene(i); Show.changed = true; }
}

void ClearShapes(Entity e, Filled) { cmd.Delete(e); }
void ClearLabels(Entity e, Label) { cmd.Delete(e); }

float3 hueOf(float n) { return 0.6 + 0.4 * cos(Tau * (n + float3(0, 0.33, 0.67))); }

void SpawnShapes()
{
    Show.changed = false;
    if (Show.scene == Scene.Gallery) {
        for (uint i = 0; i < Shapes; i++) {
            float2 at = float2(160 + 320 * (i / 2), 320 + 480 * (i & 1));
            cmd.Spawn(Filled, Shape(i), Home(at, 140, 0.1), Hue(hueOf(i / 2 * 0.15)));
            text.Text words = text.makeText("", 22, text.TextCentre);
            text.textAdd(words, Built.cells[i]);
            text.textAdd(words, " cells");
            cmd.Spawn(Label, words, DrawRect(rect: float4(at + float2(-150, 160), 300, 30)));
        }
        cmd.Spawn(Label, text.makeText("nonzero", 28), DrawRect(rect: float4(40, 60, 400, 40)));
        cmd.Spawn(Label, text.makeText("even-odd", 28), DrawRect(rect: float4(40, 540, 400, 40)));
    }
    else if (Show.scene == Scene.Crowd) {
        for (uint i = 0; i < Copies; i++) {
            float2 at = frac(float2(i * 0.754877, i * 0.569840)) * screenSize;
            cmd.Spawn(Filled, Shape(i % Shapes), Home(at, 12, 0.5), Hue(hueOf(i * 0.618)));
        }
    }
    else cmd.Spawn(Filled, Shape(2 * 2 + EvenOdd), Home(0, 0, 0.05), Hue(hueOf(0.3)));
}

/// The point the zooms go to: where two of the loops cross, or the top of one.
float2 focus() { return float2(0, Show.scene == Scene.Crossing ? -0.75572768 : -0.93805571); }

void PlaceShapes(ref Place p, in Home h)
{
    float angle = time * h.turnSpeed;
    p.turn = float2(cos(angle), sin(angle));
    p.scale = h.scale * (1 + 0.1 * sin(time * 0.5));
    p.centre = h.centre;
    if (Show.scene == Scene.Crossing || Show.scene == Scene.Edge) {
        p.scale = HeldZoom > 0 ? HeldZoom : 400 * exp2(4 - 4 * cos(time * 0.4));
        p.centre = screenSize * 0.5 - turned(focus(), p.turn) * p.scale;
    }
}

float2 turned(float2 v, float2 turn) { return float2(v.x * turn.x - v.y * turn.y, v.x * turn.y + v.y * turn.x); }
float2 toShape(Place p, float2 pixel) { return turned(pixel - p.centre, float2(p.turn.x, -p.turn.y)) / p.scale; }

// ── Drawing ──

/// How many strips a cell is cut into: more when it is big, so that its quads keep close to its curves.
uint stripsAt(float scale) { return clamp(uint(scale / 100), 1, 8); }
uint cellCount(uint shape) { return min(Built.cells[shape], MostCells); }
uint meshletCount(uint shape, float scale) { return (cellCount(shape) * stripsAt(scale) + 31) / 32; }

/// Two straight lines either side of an arc between heights y0 and y1: no pixel to the left of `least` or to the right of
/// `most` touches it. x is at y0, y is at y1.
struct Sides { float2 least; float2 most; };

Sides sidesOf(Arc q, Cell c, float y0, float y1, float pixel)
{
    float from = clamp(y0 - pixel * 0.5, c.low, c.high), to = clamp(y1 + pixel * 0.5, c.low, c.high);
    float t0 = alongAt(q, from), t1 = alongAt(q, to);
    float2 p0 = pointAt(q, t0), p1 = pointAt(q, t1), middle = pointAt(q, (t0 + t1) * 0.5);
    float slope = (p1.x - p0.x) / max(to - from, 1e-9);
    float sag = middle.x - (p0.x + slope * (middle.y - from));        // the arc is farthest from its chord halfway along
    float margin = abs(slope) * min(pixel, to - from) + pixel * 0.5;
    float2 line = p0.x + slope * (clamp(float2(y0, y1), from, to) - from);
    Sides s;
    s.least = line + min(sag, 0) - margin;
    s.most = line + max(sag, 0) + margin;
    return s;
}

/// The heights of a cell that can show: its own, half a pixel over, and on the target. A deep zoom so spends its strips on
/// what is seen. Every pixel works these out again to know which strip is its own.
float2 shownHeights(Cell c, Place p)
{
    float2 middle = toShape(p, screenSize * 0.5);
    float reach = (abs(p.turn.x) * screenSize.y + abs(p.turn.y) * screenSize.x) * 0.5 / p.scale, half = 0.5 / p.scale;
    return float2(max(c.low - half, middle.y - reach), min(c.high + half, middle.y + reach));
}

uint stripOf(float2 heights, uint strips, float y)
{
    return uint(clamp((y - heights.x) / max(heights.y - heights.x, 1e-20) * strips, 0, strips - 1));
}

// What a quad's pixels have to work out (uv.x).
const float OnLeft = 0, Inside = 1, OnRight = 2, OnBoth = 3;

/// A thread for each strip of each cell: a quad along its left arc, one along its right, and between them one whose pixels
/// are wholly inside. Strips reach half a pixel into each other and a pixel draws only its own: their corners don't meet, so
/// edges alone would miss pixels or draw them twice.
[Meshlet(256, 192, meshletCount(s.index, p.scale))]
void PlaceCells(Meshlet m, in Shape s, in Place p)
{
    uint strips = stripsAt(p.scale), strip = m.part * 32 + m.thread;
    uint count = min(cellCount(s.index) * strips - m.part * 32, 32);
    m.setCounts(count * 8, count * 6);
    if (m.thread >= count) return;
    uint row = s.index * MostCells + strip / strips;
    Cell c = cells[row];
    float pixel = 1 / p.scale;
    float2 heights = shownHeights(c, p);
    float y0 = lerp(heights.x, heights.y, float(strip % strips) / strips) - pixel * 0.5;
    float y1 = lerp(heights.x, heights.y, float(strip % strips + 1) / strips) + pixel * 0.5;
    Sides left = sidesOf(c.left, c, y0, y1, pixel), right = sidesOf(c.right, c, y0, y1, pixel);
    float middle = toShape(p, screenSize * 0.5).x, reach = dot(abs(p.turn), screenSize) * 0.5 * pixel;
    bool shown = heights.x < heights.y && min(left.least.x, left.least.y) < middle + reach && max(right.most.x, right.most.y) > middle - reach;
    bool open = all(left.most < right.least);
    float2 xs[4] = { left.least, open ? left.most : right.most, right.least, right.most };
    float kinds[3] = { open ? OnLeft : OnBoth, Inside, OnRight };
    uint first = m.thread * 8;
    for (uint k = 0; k < 8; k++) {
        float2 at = float2((k & 1) == 0 ? xs[k / 2].x : xs[k / 2].y, (k & 1) == 0 ? y0 : y1);
        float2 target = (turned(at * p.scale, p.turn) + p.centre) / screenSize;
        m.setCorner(first + k, float4(target.x * 2 - 1, 1 - target.y * 2, 0, 1), float2(k / 2, 0), 0, 1, float3(row, kinds[0], strip % strips), 0);
    }
    for (uint k = 0; k < 3; k++) {
        uint a = first + k * 2;
        bool drawn = shown && (k == 0 || open);
        m.setTriangle(m.thread * 6 + k * 2, a, drawn ? a + 1 : a, drawn ? a + 3 : a);
        m.setTriangle(m.thread * 6 + k * 2 + 1, a, drawn ? a + 3 : a, drawn ? a + 2 : a);
    }
}

/// The mean of saturate(x) as x goes evenly from a to b.
float meanInside(float a, float b)
{
    if (abs(b - a) < 0.01) return saturate((a + b) * 0.5);
    float2 x = float2(a, b), area = select(x < 1, 0.5 * max(x, 0) * max(x, 0), x - 0.5);
    return (area.y - area.x) / (b - a);
}

/// The part of the pixel at `at` right of an arc, between two heights inside the pixel.
float rightOf(Arc q, float2 at, float low, float high, float scale)
{
    float sum = 0, before = (at.x - acrossAt(q, low)) * scale + 0.5;
    for (uint i = 1; i <= Rows; i++) {
        float now = (at.x - acrossAt(q, lerp(low, high, float(i) / Rows))) * scale + 0.5;
        sum += meanInside(before, now);
        before = now;
    }
    return sum / Rows;
}

/// The part of the pixel inside its cell.
[Blend(Add)]
colour CellLook(in Shape s, in Place p, in Hue h, Pixel px)
{
    Cell c = cells[uint(round(px.worldPos.x))];
    float2 at = toShape(p, px.screenUv * screenSize);
    if (stripOf(shownHeights(c, p), stripsAt(p.scale), at.y) != uint(round(px.worldPos.z))) return 0;
    float low = max(c.low, at.y - 0.5 / p.scale), high = min(c.high, at.y + 0.5 / p.scale);
    if (low >= high) return 0;
    float kind = px.worldPos.y > 1 ? OnBoth : floor(px.uv.x), wide = 1;
    if (kind == OnLeft || kind == OnBoth) wide = rightOf(c.left, at, low, high, p.scale);
    if (kind == OnRight || kind == OnBoth) wide -= rightOf(c.right, at, low, high, p.scale);
    float cover = saturate(wide) * (high - low) * p.scale;
    return float4(h.colour, cover);
}

/// The added-up cells over a background. Where shapes overlap the sum passes 1 and is scaled back.
[Opaque]
colour SheetLook(Sheet, Pixel px)
{
    float4 sum = sampleSurface(coverage.claim(), px.screenUv);
    float3 behind = lerp(float3(0.10, 0.11, 0.14), float3(0.05, 0.05, 0.08), px.screenUv.y);
    return float4(behind * (1 - saturate(sum.a)) + sum.rgb / max(sum.a, 1), 1);
}
