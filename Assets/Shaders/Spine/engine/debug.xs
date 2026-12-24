module engine.debug;
using engine.camera as camera;
using engine.text as text;
using engine.view as view;

// Lines, shapes and words any system can draw to show what it does, over everything else.
//
//     using engine.debug as debug;
//     void Aim(in place.Position p, in Gun g) { debug.arrow(p.position, p.position + g.way * 200, float3(1, 0.5, 0)); }
//     void Hit(Struck s) { debug.circle(s.at, 30, float3(1, 0, 0), seconds: 1); }
//     void Frame() { …; debug.Draw(); }          // last in the list
//
// Places are the world's, seen by engine.camera's flat camera or the main View; without either they are pixels of a picture 1080 high.
// Widths and letters are in those pixels however near the camera is. Each mark lasts one frame, one of a step until the next step, or `seconds`.
//
// `debug.Drawing.on = false` stops all of it: a call is then one test, and nothing is drawn. A program that doesn't use the module has none of it.

/// `shown` is how many marks the last frame drew (those with `seconds` counted till they are replaced) and `dropped` how many there was no room for;
/// the next frame has it.
public singleton Drawing { bool on = true; uint shown; uint dropped; }

const uint MostRows = 262144;       // of a frame
const uint KeptRows = 4096;         // of those with `seconds`: past them the newest replace the oldest
const uint Line = 0, Letter = 1, Ring = 2, Disc = 3;
const uint OfFrame = 0, OfStep = 1, Kept = 2;
const float Near = 0.05;

struct Mark { float3 a; uint kind; float3 b; float size; float3 colour; float until; };

[Uncompared] pool Buffer frameMarks { type: Mark, rows: 1024 };
[Uncompared] pool Buffer stepMarks { type: Mark, rows: 1024 };
[Uncompared] pool Buffer keptMarks { type: Mark, rows: 4096 };

[Scratch] singleton Counts { uint frame; uint step; uint kept; }
[EachClock] singleton Clock { bool steps; }

component Drawer { uint which; }
prefab Layer { Drawer; DynamicMesh; DrawOrder(4000000000); }
singleton FrameLayer : Layer { }
singleton StepLayer : Layer { Drawer(1); }
singleton KeptLayer : Layer { Drawer(2); }

// ── Drawing ──

public void line(float3 a, float3 b, float3 colour, float width = 2, float seconds = 0) { put(Line, a, b, width, colour, seconds); }

/// A line with a head at `to`.
public void arrow(float3 from, float3 to, float3 colour, float width = 2, float seconds = 0)
{
    line(from, to, colour, width, seconds);
    float3 way = to - from;
    float3 side = cross(way, abs(way.z) > 0.9 * length(way) ? float3(0, 1, 0) : float3(0, 0, 1));
    if (dot(side, side) == 0) return;
    side = normalize(side) * length(way) * 0.08;
    line(to, to - way * 0.16 + side, colour, width, seconds);
    line(to, to - way * 0.16 - side, colour, width, seconds);
}

/// Three lines through a point, `size` from end to end.
public void plus(float3 at, float size, float3 colour, float width = 2, float seconds = 0)
{
    float h = size * 0.5;
    line(at - float3(h, 0, 0), at + float3(h, 0, 0), colour, width, seconds);
    line(at - float3(0, h, 0), at + float3(0, h, 0), colour, width, seconds);
    if (inSpace()) line(at - float3(0, 0, h), at + float3(0, 0, h), colour, width, seconds);
}

/// The edges of a box `size` across around `at`, turned by the quaternion `turned`. Without depth it is a rectangle.
public void box(float3 at, float3 size, float3 colour, float width = 2, float seconds = 0, float4 turned = float4(0, 0, 0, 1))
{
    uint edges = size.z == 0 ? 4 : 12;
    for (uint i = 0; i < edges; i++) {
        uint axis = i / 4;
        float u = (i & 1) != 0 ? 0.5 : -0.5, v = (i & 2) != 0 ? 0.5 : -0.5;
        float3 a = axis == 0 ? float3(-0.5, u, v) : axis == 1 ? float3(u, -0.5, v) : float3(u, v, -0.5);
        float3 b = axis == 0 ? float3(0.5, u, v) : axis == 1 ? float3(u, 0.5, v) : float3(u, v, 0.5);
        if (edges == 4) {
            a = i < 2 ? float3(-0.5, u, 0) : float3(u, -0.5, 0);
            b = i < 2 ? float3(0.5, u, 0) : float3(u, 0.5, 0);
        }
        line(at + turn(turned, a * size), at + turn(turned, b * size), colour, width, seconds);
    }
}

/// A ring that faces the eye, so it is a ball's outline in 3D.
public void circle(float3 at, float radius, float3 colour, float width = 2, float seconds = 0) { put(Ring, at, float3(radius, 0, 0), width, colour, seconds); }

/// A dot `size` pixels across.
public void spot(float3 at, float3 colour, float size = 8, float seconds = 0) { put(Disc, at, float3(0, 0, 0), size, colour, seconds); }

/// Words, their first letter at `at`, `size` pixels high.
public void label(float3 at, Characters words, float3 colour = float3(1, 1, 1), float size = 18, float seconds = 0)
{
    if (!Drawing.on) return;
    float pen = 0;
    for (uint i = 0; i < words.count; i++) pen = letter(at, words.points[i], pen, colour, size, seconds);
}

/// Words and a number after them, with `decimals` places.
public void label(float3 at, Characters words, float number, uint decimals = 2, float3 colour = float3(1, 1, 1), float size = 18, float seconds = 0)
{
    if (!Drawing.on) return;
    text.Text t = {};
    text.textAdd(t, words);
    text.textAddFixed(t, number, decimals);
    float pen = 0;
    for (uint i = 0; i < t.count; i++) pen = letter(at, text.textGetChar(t, i), pen, colour, size, seconds);
}

float letter(float3 at, uint code, float pen, float3 colour, float size, float seconds)
{
    if (code != 32) put(Letter, at, float3(pen, asfloat(code), 0), size, colour, seconds);
    return pen + text.textAdvance(code, text.Sans, size);
}

void put(uint kind, float3 a, float3 b, float size, float3 colour, float seconds)
{
    if (!Drawing.on) return;
    Mark m = { a, kind, b, size, colour, gameTime + seconds };
    if (seconds > 0) keptMarks[Counts.kept++ % KeptRows] = m;
    else if (Clock.steps) {
        uint row = Counts.step++;
        if (row < stepMarks.rows) stepMarks[row] = m;
    }
    else {
        uint row = Counts.frame++;
        if (row < frameMarks.rows) frameMarks[row] = m;
    }
}

float3 turn(float4 q, float3 v) { return v + 2 * cross(q.xyz, cross(q.xyz, v) + q.w * v); }

// ── Each frame ──

void BeforeFrame()
{
    uint frame = Counts.frame, step = Counts.step;
    bool room = frameMarks.reserve(min(frame, MostRows));
    room &= stepMarks.reserve(min(step, MostRows));
    if (!room) return;
    Counts.frame = 0;
}

void BeforeStep() { Counts.step = 0; Clock.steps = true; }

/// Draws this frame's marks. Call it last in Frame.
public void Draw() { CountMarks(); PlaceLayers(); }

uint marksOf(uint which)
{
    return which == OfFrame ? min(Counts.frame, frameMarks.rows) : which == OfStep ? min(Counts.step, stepMarks.rows) : min(Counts.kept, KeptRows);
}

void CountMarks()
{
    Drawing.shown = Drawing.on ? marksOf(OfFrame) + marksOf(OfStep) + marksOf(Kept) : 0;
    Drawing.dropped = Counts.frame + Counts.step - marksOf(OfFrame) - marksOf(OfStep);
}

void PlaceLayers(ref DynamicMesh mesh, in Drawer d) { mesh = DynamicMesh(Drawing.on ? marksOf(d.which) : 0); }

Mark markOf(uint which, uint row) { return which == OfFrame ? frameMarks[row] : which == OfStep ? stepMarks[row] : keptMarks[row]; }

bool inSpace() { return camera.Main.camera == 0 || !camera.Main.flat; }

/// A world place in pixels of the target, and how many a unit is there. `ahead` is how far it is before the eye, 1 without one.
float2 toPixels(float3 at, view.View v, bool space, out float ahead, out float unit)
{
    ahead = 1;
    if (space) {
        float4 clip = view.viewClip(v, at);
        ahead = clip.w;
        unit = v.pixelsPerUnit * screenSize.y / 1080 / max(ahead, Near);
        return (clip.xy / max(ahead, Near) * float2(0.5, -0.5) + 0.5) * screenSize;
    }
    bool flat = camera.Main.camera != 0;
    unit = flat ? camera.pixelsPerUnit() : screenSize.y / 1080;
    return flat ? camera.toScreen(at.xy) : at.xy * unit;
}

[Corners(6)]
void PlaceMark(Corner c, in Drawer d)
{
    static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
    float2 uv = corners[c.index];
    Mark m = markOf(d.which, c.primitive);
    view.View v;
    bool space = inSpace() && view.drawnView(v) && v.pixelsPerUnit > 0;
    float scale = screenSize.y / 1080, unit, ahead;
    bool drawn = d.which != Kept || m.until > gameTime;
    float2 at = toPixels(m.a, v, space, ahead, unit), pixel = at, local = float2(0, 0), size = float2(0, 0);
    if (m.kind == Line) {
        float other, unused;
        float3 a = m.a, b = m.b;
        float2 end = toPixels(b, v, space, other, unused);
        if (ahead < Near && other < Near) drawn = false;
        else if (ahead < Near) at = toPixels(lerp(a, b, (Near - ahead) / (other - ahead)), v, space, ahead, unit);
        else if (other < Near) end = toPixels(lerp(b, a, (Near - other) / (ahead - other)), v, space, other, unused);
        float2 way = end - at;
        float far = length(way), half = m.size * scale * 0.5 + 1;
        way = far > 0 ? way / far : float2(1, 0);
        local = float2(lerp(-half, far + half, uv.x), lerp(-half, half, uv.y));
        size = float2(far, m.size * scale);
        pixel = at + way * local.x + float2(-way.y, way.x) * local.y;
    }
    else {
        if (ahead < Near) drawn = false;
        if (m.kind == Letter) {
            float letters = m.size * scale;
            uint code = asuint(m.b.y);
            float2 from = float2(text.snapPen(at.x + m.b.x * scale, code, text.Sans, letters), text.snappedTop(at.y, letters));
            local = lerp(float2(-0.15, -0.1) * letters, float2(1.25, 1.5) * letters, uv);
            size = float2(letters, letters);
            pixel = from + local;
        }
        else {
            float radius = m.kind == Ring ? m.b.x * unit : m.size * scale * 0.5;
            float reach = radius + m.size * scale + 1;
            local = lerp(float2(-reach, -reach), float2(reach, reach), uv);
            size = float2(radius, m.size * scale);
            pixel = at + local;
        }
    }
    // All six corners in one place past the edge: no triangle.
    float4 clip = drawn ? float4(pixel * float2(2, -2) / screenSize + float2(-1, 1), 0, 1) : float4(2, 2, 0, 1);
    c.place(clip, uv, local, size, float3(0, 0, 0), float3(0, 0, 0));
}

[Blend(Premultiplied)]
colour MarkLook(DynamicMesh, in Drawer d, Pixel px)
{
    Mark m = markOf(d.which, px.primId);
    float2 p = px.local, size = px.rectSize;
    float cover = 0;
    if (m.kind == Line) cover = saturate(size.y * 0.5 + 0.5 - length(float2(p.x - clamp(p.x, 0, size.x), p.y)));
    else if (m.kind == Ring) cover = saturate(size.y * 0.5 + 0.5 - abs(length(p) - size.x));
    else if (m.kind == Disc) cover = saturate(size.x + 0.5 - length(p));
    else cover = text.glyphCoverage(asuint(m.b.y), text.Sans, p, size.x);
    return float4(m.colour * cover, cover);
}
