module ar_infinity.map;
using ar_infinity.shapes;
using ar_infinity.argon as argon;
using ar_infinity.aero as aero;
using ar_infinity.rafis as rafis;
using ar_infinity.cookiezi as cookiezi;
using ar_infinity.whitecat as whitecat;
using ar_infinity.cyber as cyber;
using ar_infinity.apex as apex;
using ar_infinity.frost as frost;
using ar_infinity.winter as winter;

// An osu! map of up to 16,384 objects, and what each of its parts looks like at a pixel. ar_infinity/draw draws it fast and
// ar_infinity/reference plainly; both call the same functions here, so their pictures can be compared. MakeMap makes a map up;
// ar_infinity/osu_map takes in a real one.
//
// As in osu!: an earlier object is drawn over a later one, a slider's body is one shape (it doesn't darken where it crosses itself),
// and all approach circles are in a layer of their own above every object, a later one over an earlier one.

public const uint Objects = 10000;           // in the map made here
public const uint MostObjects = 16384;
public const uint MostCurvePoints = 524288;
const uint Segments = 32;                   // of a slider made here; one from a file has as many as its shape needs
const uint CurvePoints = Segments + 1;
public const float FadeTime = 0.24;         // a hit object's fade, in seconds
public const float RingFadeTime = 0.05;     // its approach circle's
public const float RingWidth = 0.06;        // of its radius
public const float RingAlpha = 0.9;
const float FollowSize = 2.2;        // the circle around a slider's ball, of its radius
const float PixelsPerUnit = 2.25;           // a playfield of 512x384 units
const float2 Corner = float2(384, 108);
const float Quarter = 0.075;                // a quarter of a beat at 200 BPM
const float SliderSpeed = 600;              // units a second
const uint PatternLength = 16;
public const uint SliderBit = 0x80000000;
public const uint SpinnerBit = 0x40000000;

public struct HitObject { public float2 head; public float start; public float end; public uint style; public uint curve; };
// style: the combo's colour (3 bits), a slider's pieces (10), its number (6), how often its ball goes along it (8), then what it is.
// curve: where its points start in `curves`, one more than its pieces.

/// An approach circle this frame.
public struct Ring { public float2 centre; public float inverse; public float halfRadius; public float3 colour; public float alpha; };

public pool Buffer objects { type: HitObject, rows: MostObjects };
public pool Buffer curves { type: float2, rows: MostCurvePoints };
/// A circle around each run of a slider's pieces, 32 for each object: centre and radius.
public pool Buffer runCircles { type: float4, rows: 524288 };
/// The latest end of the objects up to and with each, so a search for the first that is still there works when some overlap.
public pool Buffer ends { type: float, rows: MostObjects };
public pool Buffer balls { type: float4, rows: MostObjects };    // where each slider's ball is this frame, and which way it goes
pool Buffer handles { type: float4, rows: 10000 };          // a slider's two middle control points
pool Buffer tails { type: float2, rows: 10000 };

public singleton Map {
    uint many;
    float lastStart; float lastEnd;
    uint sliders;
    /// The combos' colours, in whole steps of 1/255.
    float4 colours[8] = { float4(255, 140, 31, 255) / 255, float4(51, 217, 89, 255) / 255, float4(51, 140, 255, 255) / 255, float4(242, 64, 102, 255) / 255, 0, 0, 0, 0 };
    float3 border = float3(1, 1, 1);
    uint skin = 3;
    float bgDim = 0.45;
    float circleSize = 4;
    float approachRate = 9;
}
/// The skins: the plain one here, ar_infinity/argon, aero, rafis, cookiezi, whitecat, cyber, apex, frost and winter.
public const uint Plain = 0;
public const uint Argon = 1;
public const uint Aero = 2;
public const uint Rafis = 3;
public const uint Cookiezi = 4;
public const uint WhiteCat = 5;
public const uint Cyber = 6;
public const uint Apex = 7;
public const uint Frost = 8;
public const uint Winter = 9;
public const uint Skins = 10;

public float radiusForCS(float cs) { return 32 * (1 - 0.7 * (cs - 5) / 5) * PixelsPerUnit; }
public float effectiveCS(bool hr) { return hr ? min(Map.circleSize * 1.3, 10) : Map.circleSize; }
public float effectiveAR(bool hr) { return hr ? min(Map.approachRate * 1.4, 10) : Map.approachRate; }
public float preemptForAR(float ar) { return ar < 5 ? 1.2 + 0.12 * (5 - ar) : ar > 5 ? 1.2 - 0.15 * (ar - 5) : 1.2; }
public float fadeInForAR(float ar) { return ar < 5 ? 0.8 + 0.08 * (5 - ar) : ar > 5 ? 0.8 - 0.10 * (ar - 5) : 0.8; }

/// Object opacity before it is hit: osu!'s normal fade-in, or Hidden's fade-in followed by fade-out.
public float approachAlpha(HitObject o, float time, float preempt, float fadeIn, bool hd, bool arInfinity)
{
    if (arInfinity || isSpinner(o)) return 1;
    if (time < o.start - preempt) return 0;
    if (time < o.start) {
        float elapsed = time - (o.start - preempt);
        if (!hd) return saturate(elapsed / max(fadeIn, 1e-4));
        float hdIn = 0.4 * preempt, hdOut = 0.3 * preempt;
        return elapsed < hdIn ? saturate(elapsed / max(hdIn, 1e-4)) : saturate(1 - (elapsed - hdIn) / max(hdOut, 1e-4));
    }
    if (!hd) return 1;
    if (isSlider(o)) return saturate(1 - (time - o.start) / max(o.end - o.start, 0.05));
    return 0;
}

/// How long a circle takes to go after its hit, and how far from its centre it shows by then, of its radius.
public float hitTime()
{
    if (Map.skin == Rafis) return rafis.HitTime;
    if (Map.skin == Cookiezi) return cookiezi.HitTime;
    if (Map.skin == WhiteCat) return whitecat.HitTime;
    if (Map.skin == Cyber) return cyber.HitTime;
    if (Map.skin == Apex) return apex.HitTime;
    if (Map.skin == Frost) return frost.HitTime;
    if (Map.skin == Winter) return winter.HitTime;
    return Map.skin == Aero ? aero.HitTime : Map.skin == Argon ? argon.HitTime : FadeTime;
}
public float mostGrown()
{
    if (Map.skin == Rafis) return rafis.MostGrown;
    if (Map.skin == Cookiezi) return cookiezi.MostGrown;
    if (Map.skin == WhiteCat) return whitecat.MostGrown;
    if (Map.skin == Cyber) return cyber.MostGrown;
    if (Map.skin == Apex) return apex.MostGrown;
    if (Map.skin == Frost) return frost.MostGrown;
    if (Map.skin == Winter) return winter.MostGrown;
    return Map.skin == Aero ? aero.MostGrown : Map.skin == Argon ? argon.MostGrown : 1.4;
}
public float followSize()
{
    if (Map.skin == Rafis) return rafis.FollowSize;
    if (Map.skin == Cookiezi) return cookiezi.FollowSize;
    if (Map.skin == WhiteCat) return whitecat.FollowSize;
    if (Map.skin == Cyber) return cyber.FollowSize;
    if (Map.skin == Apex) return apex.FollowSize;
    if (Map.skin == Frost) return frost.FollowSize;
    if (Map.skin == Winter) return winter.FollowSize;
    return Map.skin == Aero ? aero.FollowSize : Map.skin == Argon ? argon.FollowSize : FollowSize;
}
public float3 ringColour(uint style)
{
    uint combo = style & 7;
    if (Map.skin == Rafis) return rafis.ringColour(combo);
    if (Map.skin == Cookiezi) return cookiezi.ringColour(combo);
    if (Map.skin == WhiteCat) return whitecat.ringColour(combo);
    if (Map.skin == Cyber) return cyber.ringColour(combo);
    if (Map.skin == Apex) return apex.ringColour(combo);
    if (Map.skin == Frost) return frost.ringColour(combo);
    if (Map.skin == Winter) return winter.ringColour(combo);
    return comboColour(style);
}

public bool isSlider(HitObject o) { return (o.style & SliderBit) != 0; }
public bool isSpinner(HitObject o) { return (o.style & SpinnerBit) != 0; }
public uint piecesOf(HitObject o) { return (o.style >> 3) & 1023; }
/// A slider's pieces in runs, at most 32 of them: how many pieces one is.
public uint runOf(HitObject o) { return (piecesOf(o) + 31) / 32; }
uint slidesOf(HitObject o) { return (o.style >> 19) & 255; }
public uint styleOf(uint colour, uint pieces, uint number, uint slides) { return colour | (pieces << 3) | (min(number, 63) << 13) | (min(slides, 255) << 19); }
public float3 comboColour(uint style) { return Map.colours[style & 7].rgb; }
uint numberOf(uint style) { return (style >> 13) & 63; }

// ---- Making the map ----

/// After this, every object and curve of the map is there.
public void MakeMap()
{
    PlaceObjects();
    TraceCurves();
    Measure();
}

uint scramble(uint x)
{
    x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
    return x;
}
float chance(uint i, uint kind) { return (scramble(i * 8 + kind + 1) >> 8) / 16777216.0; }

bool inField(float2 p) { return all(p >= float2(16, 16)) && all(p <= float2(496, 368)); }
float2 intoField(float2 p) { return clamp(p, float2(16, 16), float2(496, 368)); }

/// Goes `far` from `from` along `turn`, turned until it stays on the playfield.
float2 stepFrom(float2 from, inout float turn, float far)
{
    for (uint n = 0; n < 12; n++) {
        float2 to = from + float2(cos(turn), sin(turn)) * far;
        if (inField(to)) return to;
        turn += 0.6;
    }
    return intoField(from);
}

float2 bezier(float2 a, float2 b, float2 c, float2 d, float t)
{
    float s = 1 - t;
    return a * (s * s * s) + b * (3 * s * s * t) + c * (3 * s * t * t) + d * (t * t * t);
}

/// One thread writes the map from start to end, each object placed from where the one before it ended. Out of every four patterns
/// one is circles only (a stream, a stack or jumps), one sliders only, and two take turns.
void PlaceObjects()
{
    float2 at = float2(256, 192);
    float turn = 0, clock = 1.5;
    uint sliders = 0;
    for (uint i = 0; i < Objects; i++) {
        uint pattern = i / PatternLength, step = i % PatternLength, kind = pattern % 4;
        uint circles = scramble(pattern + 77) % 3;
        bool slider = kind == 1 || (kind >= 2 && (step & 1) == 1);
        float gap = Quarter;
        if (step == 0) turn = chance(pattern, 5) * 6.2831853;
        if (kind == 0 && circles == 0) {                     // a stream
            turn += (chance(pattern, 1) - 0.5) * 0.7;
            at = stepFrom(at, turn, step == 0 ? 90 : 14 + 16 * chance(pattern, 2));
        }
        else if (kind == 0 && circles == 1) {                // stacks of four
            if (step % 4 == 0) turn += 2;
            at = step % 4 == 0 ? stepFrom(at, turn, 130) : at - 3.5;
        }
        else {                                               // jumps, and the way to a slider
            turn += 2.1 + (chance(i, 1) - 0.5) * 1.2;
            at = stepFrom(at, turn, slider || kind != 0 ? 60 + 80 * chance(i, 2) : 110 + 90 * chance(i, 2));
            if (!slider) gap = 2 * Quarter;
        }

        HitObject o;
        o.head = round((Corner + at * PixelsPerUnit) * 16) / 16;
        o.start = clock;
        o.end = clock;
        o.style = styleOf(pattern % 4, 0, step + 1, 1);
        o.curve = i * CurvePoints;
        if (slider) {
            // An arc, an S or a loop.
            float far = 90 + 130 * chance(i, 3), bend = (chance(i, 4) - 0.5) * 3;
            float2 b, c, d = stepFrom(at, turn, far);
            float2 along = d - at, aside = float2(-along.y, along.x) * bend;
            float shape = chance(i, 6);
            if (shape < 0.5) { b = at + along * 0.3 + aside * 0.5; c = at + along * 0.7 + aside * 0.5; }
            else if (shape < 0.85) { b = at + along * 0.35 + aside * 0.6; c = at + along * 0.65 - aside * 0.6; }
            else { b = at + along * 1.3 + aside * 0.9; c = at - along * 0.3 + aside * 0.9; }
            b = intoField(b);
            c = intoField(c);
            float long = 0;
            float2 last = at;
            for (uint k = 1; k <= 16; k++) { float2 p = bezier(at, b, c, d, k / 16.0); long += distance(p, last); last = p; }
            handles[i] = float4(Corner + b * PixelsPerUnit, Corner + c * PixelsPerUnit);
            tails[i] = Corner + d * PixelsPerUnit;
            o.style = styleOf(pattern % 4, Segments, step + 1, 1) | SliderBit;
            o.end = clock + max(long / SliderSpeed, 2 * Quarter);
            at = d;
            sliders++;
        }
        objects[i] = o;
        clock = o.end + gap;
        Map.lastStart = o.start;
        Map.lastEnd = o.end;
    }
    Map.sliders = sliders;
    Map.many = Objects;
}

/// Cuts each slider's bezier into pieces of the same length, so a ball that takes the same time over each moves at a constant
/// speed on exactly the curve that is drawn.
[Threads(Objects)] void TraceCurves(uint i)
{
    HitObject o = objects[i];
    if (!isSlider(o)) return;
    float2 a = o.head, b = handles[i].xy, c = handles[i].zw, d = tails[i];
    const uint Fine = 1024;
    float whole = 0, walked = 0;
    float2 last = a;
    for (uint k = 1; k <= Fine; k++) { float2 p = bezier(a, b, c, d, k / 1024.0); whole += distance(p, last); last = p; }
    uint next = 1;
    last = a;
    curves[i * CurvePoints] = a;
    for (uint k = 1; k <= Fine; k++) {
        float2 p = bezier(a, b, c, d, k / 1024.0);
        float piece = distance(p, last);
        while (next < Segments && walked + piece >= whole * next / Segments) {
            float share = (whole * next / Segments - walked) / max(piece, 1e-6);
            curves[i * CurvePoints + next] = lerp(last, p, share);
            next++;
        }
        walked += piece;
        last = p;
    }
    while (next <= Segments) { curves[i * CurvePoints + next] = d; next++; }
}

/// Works out what the drawing needs to know of a map, once its objects and curves are there.
public void Measure()
{
    MeasureEnds();
    MeasureRuns();
}
void MeasureEnds()
{
    float latest = 0;
    for (uint i = 0; i < Map.many; i++) { latest = max(latest, objects[i].end); ends[i] = latest; }
}
/// Fills runCircles.
[Threads(Map.many)] void MeasureRuns(uint i)
{
    HitObject o = objects[i];
    if (!isSlider(o)) return;
    uint pieces = piecesOf(o), run = runOf(o);
    for (uint k = 0; k * run < pieces; k++) {
        uint first = o.curve + k * run, last = o.curve + min((k + 1) * run, pieces);
        float2 low = curves[first], high = low;
        for (uint n = first + 1; n <= last; n++) { low = min(low, curves[n]); high = max(high, curves[n]); }
        float2 centre = (low + high) / 2;
        float r = 0;
        for (uint n = first; n <= last; n++) r = max(r, distance(centre, curves[n]));
        runCircles[i * 32 + k] = float4(centre, r + 0.01, 0);
    }
}

// ---- What a part looks like. Colours are premultiplied. ----

float toLine(float2 p, float2 a, float2 b) { return sqrt(distance2ToSegment(p, a, b)); }
/// The distance to an arc that goes clockwise from `from` through `sweep` radians.
float toArc(float2 p, float2 centre, float r, float from, float sweep)
{
    float2 q = p - centre;
    float turn = atan2(q.y, q.x) - from;
    turn -= floor(turn / 6.2831853) * 6.2831853;
    if (turn <= sweep) return abs(length(q) - r);
    float2 a = float2(cos(from), sin(from)) * r, b = float2(cos(from + sweep), sin(from + sweep)) * r;
    return min(distance(q, a), distance(q, b));
}
/// The distance to the middle of a digit's strokes. A digit is 1 wide and 2 high about the origin.
public float toDigit(uint n, float2 p)
{
    if (n == 9) p = -p;
    switch (n) {
        case 0: return abs(toLine(p, float2(0, -0.45), float2(0, 0.45)) - 0.52);
        case 1: return min(toLine(p, float2(0.1, -1), float2(0.1, 1)), toLine(p, float2(0.1, -1), float2(-0.3, -0.68)));
        case 2: return min(toArc(p, float2(0, -0.48), 0.52, 3.3, 3.5),
            min(toLine(p, float2(0.452, -0.223), float2(-0.52, 1)), toLine(p, float2(-0.52, 1), float2(0.52, 1))));
        case 3: return min(toArc(p, float2(0, -0.52), 0.48, 3.5, 4.35), toArc(p, float2(0, 0.48), 0.52, 4.712, 4.35));
        case 4: return min(toLine(p, float2(0.22, 1), float2(0.22, -1)),
            min(toLine(p, float2(0.22, -1), float2(-0.55, 0.42)), toLine(p, float2(-0.55, 0.42), float2(0.55, 0.42))));
        case 5: return min(toLine(p, float2(0.42, -1), float2(-0.36, -1)),
            min(toLine(p, float2(-0.36, -1), float2(-0.42, -0.04)), toArc(p, float2(-0.02, 0.42), 0.58, 3.95, 4.8)));
        case 7: return min(toLine(p, float2(-0.52, -1), float2(0.52, -1)), toLine(p, float2(0.52, -1), float2(-0.12, 1)));
        case 8: return min(abs(distance(p, float2(0, -0.52)) - 0.44), abs(distance(p, float2(0, 0.46)) - 0.54));
        default: return min(abs(distance(p, float2(0, 0.46)) - 0.54), toLine(p, float2(-0.47, 0.2), float2(0.2, -1)));
    }
}
float numberCover(uint n, float2 d)
{
    float size = 23 * circleScale();
    if (abs(d.x) > size * 1.6 || abs(d.y) > size * 1.3) return 0;
    float2 p = d / size;
    float from = n < 10 ? toDigit(n, p) : min(toDigit(n / 10, p + float2(0.75, 0)), toDigit(n % 10, p - float2(0.75, 0)));
    return saturate((0.17 - from) * size + 0.5);
}

/// A circle's body, overlay ring and number, `d` pixels from its centre.
float4 circleAt(float2 d, uint style, float scale, float alpha, float numberAlpha)
{
    d /= scale;
    float r = length(d);
    if (r > circleRadius() + 0.5) return 0;
    float4 body = paint(comboColour(style) * (0.5 + 0.5 * r / circleRadius()), 0.72 * alpha * saturate(circleRadius() * 0.9 + 0.5 - r));
    float4 ring = paint(float3(1, 1, 1), 0.85 * alpha * saturate(circleRadius() * 0.05 + 0.5 - abs(r - circleRadius() * 0.94)));
    float4 number = numberAlpha > 0 ? paint(float3(1, 1, 1), 0.95 * numberAlpha * numberCover(numberOf(style), d)) : 0;
    return over(number, over(ring, body));
}

/// When a slider is being followed, and so has a ball.
public bool ballOn(HitObject o, float time) { return isSlider(o) && time >= o.start && time < o.end + FadeTime; }

/// Finds this frame's balls.
public void placeBall(uint i, float time) { if (ballOn(objects[i], time)) balls[i] = ballAt(objects[i], time); }

/// Where a slider's ball is, and the way it goes: the same length of the curve in the same time, back and forth when it repeats.
float4 ballAt(HitObject o, float time)
{
    float along = saturate((time - o.start) / (o.end - o.start)) * slidesOf(o), whole = 0;
    uint slide = min(uint(along), slidesOf(o) - 1), pieces = piecesOf(o);
    along -= slide;
    if ((slide & 1) == 1) along = 1 - along;
    for (uint k = 0; k < pieces; k++) whole += distance(curves[o.curve + k], curves[o.curve + k + 1]);
    float want = along * whole;
    float2 at = curves[o.curve + pieces], way = float2(1, 0);
    for (uint k = 0; k < pieces; k++) {
        float2 a = curves[o.curve + k], b = curves[o.curve + k + 1];
        float piece = distance(a, b);
        if (piece > 1e-3) way = (b - a) / piece;
        if (want <= piece) { at = lerp(a, b, want / max(piece, 1e-6)); break; }
        want -= piece;
    }
    return float4(at, (slide & 1) == 1 ? -way : way);
}

const float SpinSpeed = 9;                  // radians a second
/// Where autoplay holds its cursor on an object, at its start, its end or between.
float2 heldAt(HitObject o, float time)
{
    time = clamp(time, o.start, o.end);
    if (isSlider(o)) return ballAt(o, time).xy;
    float turn = (time - o.start) * SpinSpeed;
    return isSpinner(o) ? o.head + 150 * float2(cos(turn), sin(turn)) : o.head;
}
/// Autoplay's cursor. `next` is the first object that starts after `time`. It gets there just in time, having set off when the one
/// before ended or half a second ahead.
public float2 cursorAt(uint next, float time)
{
    float2 from = float2(960, 540);
    float left = -1e6;
    if (next > 0) {
        HitObject before = objects[next - 1];
        from = heldAt(before, time);
        left = before.end;
    }
    if (next >= Map.many || time < left) return from;
    HitObject o = objects[next];
    left = max(left, o.start - 0.5);
    float share = saturate((time - left) / max(o.start - left, 1e-4));
    return lerp(from, heldAt(o, o.start), share * (2 - share));
}

/// A disc in the middle of the playfield that turns while it is played, with a ring that closes in until it ends. It is simpler than osu!'s.
float4 spinnerAt(float2 d, HitObject o, float time, float opacity)
{
    float r = length(d), alpha = opacity * saturate(1 - (time - o.end) / FadeTime);
    if (r > SpinnerRadius + 0.5 || alpha <= 0) return 0;
    float turn = clamp(time - o.start, 0, o.end - o.start) * SpinSpeed;
    float left = saturate((o.end - time) / max(o.end - o.start, 0.001));
    if (Map.skin == Argon) return argon.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == Aero) return aero.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == Rafis) return rafis.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == Cookiezi) return cookiezi.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == WhiteCat) return whitecat.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == Cyber) return cyber.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == Apex) return apex.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == Frost) return frost.spinner(d, turn, left, time >= o.start) * alpha;
    if (Map.skin == Winter) return winter.spinner(d, turn, left, time >= o.start) * alpha;
    float2 q = float2(d.x * cos(turn) + d.y * sin(turn), d.y * cos(turn) - d.x * sin(turn));
    float4 disc = paint(comboColour(o.style) * 0.5, 0.2 * alpha * saturate(SpinnerRadius + 0.5 - r));
    float4 rim = paint(float3(1, 1, 1), 0.8 * alpha * saturate(4.5 - abs(r - SpinnerRadius + 4)));
    float4 spokes = paint(float3(1, 1, 1), 0.6 * alpha * saturate(3.5 - min(abs(q.x), abs(q.y))) * saturate(r - 60) * saturate(SpinnerRadius * 0.8 - r));
    float4 result = over(rim, over(spokes, disc));
    if (time >= o.start) {
        float close = lerp(30, SpinnerRadius, left);
        result = over(paint(comboColour(o.style), 0.9 * alpha * saturate(5.5 - abs(r - close))), result);
    }
    return result;
}

/// From the nearest point of a slider's curve, of which only the runs in `runs` are looked at.
float2 offCurve(HitObject o, uint runs, float2 p)
{
    float nearest = 1e12;
    float2 from = 1e6;
    uint pieces = piecesOf(o), run = runOf(o);
    while (runs != 0) {
        uint k = firstbitlow(runs) * run, end = min(k + run, pieces);
        runs &= runs - 1;
        for (; k < end; k++) {
            float2 off = offSegment(p, curves[o.curve + k], curves[o.curve + k + 1]);
            float far = dot(off, off);
            if (far < nearest) { nearest = far; from = off; }
        }
    }
    return from;
}
float toCurve(HitObject o, uint runs, float2 p) { return length(offCurve(o, runs, p)); }
/// From a slider's end, back along it: how far `p` is along that way, and to its side.
float2 fromTail(HitObject o, float2 p)
{
    float2 tail = curves[o.curve + piecesOf(o)], back = normalize(curves[o.curve + piecesOf(o) - 1] - tail + 1e-6), d = p - tail;
    return float2(dot(d, back), back.x * d.y - back.y * d.x);
}

/// A circle or slider in the skin of ar_infinity/argon.
float4 argonAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < argon.HitTime && r < circleRadius() * (since > 0 ? argon.MostGrown : 1) + 0.5) {
        float number = since < 0.075 ? numberCover(numberOf(o.style), d) : 0;
        head = since > 0 ? argon.hitCircle(d, accent, number, !isSlider(o), since) : argon.circle(d, accent, number, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = argon.body(toCurve(o, runs, p), accent) * left;
    if (slidesOf(o) > 1) result = over(argon.turnBack(fromTail(o, p), accent) * left, result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * argon.FollowSize + 1, 2)) result = over(argon.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/aero.
float4 aeroAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < aero.HitTime && r < circleRadius() * (since > 0 ? aero.MostGrown : 1) + 0.5) {
        bool shows = since < 0.11;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 3) * circleScale()) : 0;
        head = since > 0 ? aero.hitCircle(d, accent, number, shade, since) : aero.circle(d, accent, number, shade);
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = aero.body(offCurve(o, runs, p), accent) * left;
    if (slidesOf(o) > 1) {
        float2 tail = curves[o.curve + piecesOf(o)];
        result = over(aero.turnBack(p - tail, normalize(curves[o.curve + piecesOf(o) - 1] - tail + 1e-6)) * left, result);
    }
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * aero.FollowSize + 1, 2)) result = over(aero.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/rafis.
float4 rafisAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < rafis.HitTime && r < circleRadius() * (since > 0 ? rafis.MostGrown : 1) + 6 * circleScale() + 0.5) {
        bool shows = since < 0.07;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 2.5) * circleScale()) : 0;
        head = since > 0 ? rafis.hitCircle(d, number, shade, !isSlider(o), since) : rafis.circle(d, number, shade, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = rafis.body(toCurve(o, runs, p)) * left;
    if (slidesOf(o) > 1) result = over(rafis.turnBack(fromTail(o, p)) * left, result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * rafis.FollowSize + 2, 2)) result = over(rafis.ball(away, balls[i].zw, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/cookiezi.
float4 cookieziAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < cookiezi.HitTime && r < circleRadius() * (since > 0 ? cookiezi.MostGrown : 1) + 6.5 * circleScale() + 0.5) {
        bool shows = since < 0.075;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 2.5) * circleScale()) : 0;
        head = since > 0 ? cookiezi.hitCircle(d, accent, number, shade, !isSlider(o), since) : cookiezi.circle(d, accent, number, shade, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = cookiezi.body(toCurve(o, runs, p)) * left;
    if (slidesOf(o) > 1) result = over(cookiezi.turnBack(fromTail(o, p)) * left, result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * cookiezi.FollowSize + 2, 2)) result = over(cookiezi.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/whitecat.
float4 whitecatAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < whitecat.HitTime && r < circleRadius() * (since > 0 ? whitecat.MostGrown : 1) + 6 * circleScale() + 0.5) {
        bool shows = since < 0.065;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 2.2) * circleScale()) : 0;
        head = since > 0 ? whitecat.hitCircle(d, accent, number, shade, !isSlider(o), since) : whitecat.circle(d, accent, number, shade, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = whitecat.body(toCurve(o, runs, p)) * left;
    if (slidesOf(o) > 1) result = over(whitecat.turnBack(fromTail(o, p)) * left, result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * whitecat.FollowSize + 2, 2)) result = over(whitecat.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/cyber.
float4 cyberAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < cyber.HitTime && r < circleRadius() * (since > 0 ? cyber.MostGrown : 1) + 9 * circleScale() + 0.5) {
        bool shows = since < 0.07;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 2.5) * circleScale()) : 0;
        head = since > 0 ? cyber.hitCircle(d, accent, number, shade, !isSlider(o), since) : cyber.circle(d, accent, number, shade, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = cyber.body(toCurve(o, runs, p), accent) * left;
    if (slidesOf(o) > 1) result = over(cyber.turnBack(fromTail(o, p), accent) * left, result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * cyber.FollowSize + 2, 2)) result = over(cyber.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/apex, with procedural molten dissolve on sliders after their end.
float4 apexAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < apex.HitTime && r < circleRadius() * (since > 0 ? apex.MostGrown : 1) + 8 * circleScale() + 0.5) {
        bool shows = since < 0.07;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 2.5) * circleScale()) : 0;
        head = since > 0 ? apex.hitCircle(d, accent, number, shade, !isSlider(o), since) : apex.circle(d, accent, number, shade, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float dissolve = saturate((time - o.end) / max(FadeTime * 1.15, 0.01));
    float4 result = apex.body(toCurve(o, runs, p), accent, p, dissolve);
    if (slidesOf(o) > 1 && dissolve < 0.5) result = over(apex.turnBack(fromTail(o, p)) * saturate(1 - dissolve * 2), result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * apex.FollowSize + 2, 2)) result = over(apex.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/frost (real multi-pass Kawase blur behind active circles runs in draw.xs).
float4 frostAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < frost.HitTime && r < circleRadius() * (since > 0 ? frost.MostGrown : 1) + 7 * circleScale() + 0.5) {
        bool shows = since < 0.07;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 2.5) * circleScale()) : 0;
        head = since > 0 ? frost.hitCircle(d, accent, number, shade, !isSlider(o), since) : frost.circle(d, accent, number, shade, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = frost.body(toCurve(o, runs, p)) * left;
    if (slidesOf(o) > 1) result = over(frost.turnBack(fromTail(o, p)) * left, result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * frost.FollowSize + 2, 2)) result = over(frost.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// The same in the skin of ar_infinity/winter.
float4 winterAt(uint i, HitObject o, uint runs, float2 p, float time)
{
    float3 accent = comboColour(o.style);
    float2 d = p - o.head;
    float since = time - o.start, r = length(d);
    float4 head = 0;
    if (since < winter.HitTime && r < circleRadius() * (since > 0 ? winter.MostGrown : 1) + 7 * circleScale() + 0.5) {
        bool shows = since < 0.075;
        float number = shows ? numberCover(numberOf(o.style), d) : 0, shade = shows ? numberCover(numberOf(o.style), d - float2(1, 2.5) * circleScale()) : 0;
        head = since > 0 ? winter.hitCircle(d, accent, number, shade, !isSlider(o), since) : winter.circle(d, accent, number, shade, !isSlider(o));
    }
    if (!isSlider(o) || head.a > 0.9999) return head;

    float left = saturate(1 - (time - o.end) / FadeTime);
    float4 result = winter.body(toCurve(o, runs, p)) * left;
    if (slidesOf(o) > 1) result = over(winter.turnBack(fromTail(o, p)) * left, result);
    result = over(head, result);
    if (ballOn(o, time)) {
        float2 away = p - balls[i].xy;
        if (dot(away, away) < pow(circleRadius() * winter.FollowSize + 2, 2)) result = over(winter.ball(away, balls[i].zw, accent, since, max(time - o.end, 0)), result);
    }
    return result;
}

/// Hit object `i` at pixel `p`. Only the runs of its curve in `runs` are looked at.
public float4 objectAt(uint i, HitObject o, uint runs, float2 p, float time, float opacity)
{
    if (isSpinner(o)) return spinnerAt(p - o.head, o, time, opacity);
    if (Map.skin == Argon) return argonAt(i, o, runs, p, time) * opacity;
    if (Map.skin == Aero) return aeroAt(i, o, runs, p, time) * opacity;
    if (Map.skin == Rafis) return rafisAt(i, o, runs, p, time) * opacity;
    if (Map.skin == Cookiezi) return cookieziAt(i, o, runs, p, time) * opacity;
    if (Map.skin == WhiteCat) return whitecatAt(i, o, runs, p, time) * opacity;
    if (Map.skin == Cyber) return cyberAt(i, o, runs, p, time) * opacity;
    if (Map.skin == Apex) return apexAt(i, o, runs, p, time) * opacity;
    if (Map.skin == Frost) return frostAt(i, o, runs, p, time) * opacity;
    if (Map.skin == Winter) return winterAt(i, o, runs, p, time) * opacity;
    float since = max(time - o.start, 0) / FadeTime;
    float alpha = opacity * saturate(1 - since), numberAlpha = opacity * saturate(1 - since * 4);
    float scale = 1 + 0.4 * (1 - (1 - saturate(since)) * (1 - saturate(since)));
    float4 head = alpha > 0 ? circleAt(p - o.head, o.style, scale, alpha, numberAlpha) : 0;
    if (!isSlider(o)) return head;

    uint pieces = piecesOf(o);
    float bodyAlpha = opacity * saturate(1 - (time - o.end) / FadeTime), r = toCurve(o, runs, p);
    float4 result = 0;
    if (r < circleRadius() + 0.5) {
        float border = saturate(r - circleRadius() * 0.88 + 0.5);
        float3 dark = comboColour(o.style) * 0.45, light = comboColour(o.style) * 0.6 + 0.25;
        result = lerp(paint(lerp(light, dark, r / circleRadius()), 0.7), paint(Map.border, 0.9), border) * (bodyAlpha * saturate(circleRadius() + 0.5 - r));
        float2 tail = curves[o.curve + pieces];
        result = over(circleAt(p - tail, o.style, 1, bodyAlpha * 0.6, 0), result);
        if (slidesOf(o) > 1) {                       // an arrow back
            float2 q = fromTail(o, p);
            q.y = abs(q.y);
            float away = sqrt(distance2ToSegment(q, float2(18, 0) * circleScale(), float2(-12, 26) * circleScale()));
            result = over(paint(float3(1, 1, 1), 0.9 * bodyAlpha * saturate(5 * circleScale() + 0.5 - away)), result);
        }
    }
    result = over(head, result);
    if (ballOn(o, time)) {
        float far = distance(p, balls[i].xy);
        if (far < circleRadius() * FollowSize + 1) {
            float4 ball = paint(lerp(float3(1, 1, 1), comboColour(o.style), 0.35), 0.9 * bodyAlpha * saturate(circleRadius() * 0.8 + 0.5 - far));
            float4 follow = paint(float3(1, 0.75, 0.3), bodyAlpha * (0.8 * saturate(4 - abs(far - circleRadius() * FollowSize + 4)) + 0.1 * saturate(circleRadius() * FollowSize - far)));
            result = over(over(follow, ball), result);
        }
    }
    return result;
}

/// An approach circle's radius: four times the circle's when it appears, the circle's own when it should be hit.
public float ringRadius(float start, float time, float preempt) { return circleRadius() * (1 + 3 * saturate((start - time) / preempt)); }
public float ringAlpha(float start, float time, float opacity) { return RingAlpha * opacity * saturate(1 - (time - start) / RingFadeTime); }
public float ringReach(float halfRadius) { return halfRadius * RingWidth + 0.5; }
/// How much of a pixel the ring covers, from its squared distance to the centre. It has no root: (d² - r²) / 2r is d - r close to the ring.
public float ringCover(float distance2, float inverse, float halfRadius)
{
    return saturate(ringReach(halfRadius) - abs(distance2 * inverse - halfRadius));
}

public float3 background(float2 p)
{
    float3 c;
    if (Map.skin == Aero) c = aero.background(p);
    else if (Map.skin == Rafis) c = rafis.background(p);
    else if (Map.skin == Cookiezi) c = cookiezi.background(p);
    else if (Map.skin == WhiteCat) c = whitecat.background(p);
    else if (Map.skin == Cyber) c = cyber.background(p);
    else if (Map.skin == Apex) c = apex.background(p);
    else if (Map.skin == Frost) c = frost.background(p);
    else if (Map.skin == Winter) c = winter.background(p);
    else c = lerp(float3(0.07, 0.07, 0.11), float3(0.02, 0.02, 0.04), p.y / 1080);
    return c * (1 - saturate(Map.bgDim));
}
