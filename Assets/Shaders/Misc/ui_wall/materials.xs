// The rows in 3D, a draw a material. grow files every row under its material (lookRows); each draw is a mesh draw over
// its own rows only, 32 a workgroup, as many workgroups as the GPU counted (pageLooks), each row a quad standing `rise`
// pixels a level out of the wall:
//
//   boxes     opaque: the root and every container; the draw keeps only which row and its depth, and boxShade colours
//             each pixel once, in compute, however many boxes stack over it
//   captions  add: rainbow words that glow over the box they sit in
//   buttons   mix: tinted glass, the box showing through, its GO solid
//   swatches  mul: stained glass, the box under it multiplied by its colour
//   meters    premultiplied: a see-through track and a fill that glows, in the one draw, and a knob (touch.xs)
//   toggles   sub: taken out of the box under it, the knob most
//
// The leaves all stand in front of a box, so a blended draw tests the boxes' depth and writes none.

const uint Each = 32;                   // rows a mesh workgroup

// Each draw's workgroups, counted on the GPU: a draw launches a copy a page (its first row is the count).
list uint boxPages[1];
list uint captionPages[1];
list uint buttonPages[1];
list uint swatchPages[1];
list uint meterPages[1];
list uint togglePages[1];

/// One thread: how many visible workgroups each material's draw takes.
system pageLooks after placeTowers once
{
    boxPages[0] = min(visPageCount[uint(Look.Boxes)], MostPages);
    captionPages[0] = min(visPageCount[uint(Look.Captions)], MostPages);
    buttonPages[0] = min(visPageCount[uint(Look.Buttons)], MostPages);
    swatchPages[0] = min(visPageCount[uint(Look.Swatches)], MostPages);
    meterPages[0] = min(visPageCount[uint(Look.Meters)], MostPages);
    togglePages[0] = min(visPageCount[uint(Look.Toggles)], MostPages);
}

/// The row a material's draw shows as its `nth` in this workgroup.
uint rowOf(Look look, uint nth)
{
    uint m = uint(look);
    uint start = visPages[m * MostPages + copy].x;
    return lookRows[m * MostNodes + start + nth];
}

/// This workgroup's corners and triangles: four and two a row.
uint2 countsOf(Look look)
{
    uint k = visPages[uint(look) * MostPages + copy].y;
    return uint2(4 * k, 2 * k);
}

/// A row's quad on the wall.
MeshPart quadOf(MeshPart m, Look look)
{
    uint t = m.thread;
    uint n = rowOf(look, t / 4);
    float2 uv = float2(t & 1, (t >> 1) & 1);
    Rectangle box = laidBoxes[n];
    Shows v = shows[n];
    Placed s = placed[v.tower];
    float2 world2 = worlds[n].world().place.apply(lerp(box.min, box.max, uv));
    float2 local = (world2 - s.topLeft.xy) * s.origin.w;
    float3 pos3 = s.origin.xyz + s.right.xyz * local.x + s.down.xyz * local.y + s.out.xyz * (float(v.depth) * max(rise, 0.25));
    m.seen(pos3, s.out.xyz, eyeOn(boxSize));
    m.corner.uv = uv;
    m.corner.local = (uv - 0.5) * box.size();
    uint first = (t / 2) * 4;
    m.triangle = (t & 1) == 0 ? uint3(first, first + 1, first + 2) : uint3(first + 1, first + 3, first + 2);
    return m;
}

/// What a shade needs of the row it draws: which, what it shows, its size, where it is from its middle, the pixel's
/// softness.
struct Drawn
{
    uint row;
    Shows v;
    float2 size;
    float2 p;
    float aa;
};

Drawn drawnOf(Look look, ItemInput i)
{
    Drawn d;
    d.row = rowOf(look, drawnTriangle / 2);
    d.v = shows[d.row];
    d.size = laidBoxes[d.row].size();
    d.p = i.local;
    d.aa = max(length(fwidth(i.local)), 1e-3);
    return d;
}

/// Lit where the pointer is (hit.xs).
colour lit(Drawn d, colour c) => d.row == pickedRow() ? c.tinted(colour(1, 0.82, 0.3), 0.55) : c;

// ---- Boxes: opaque ---------------------------------------------------------------------------------------------------

system boxQuads after touch launch row page in boxPages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Boxes) out wallDepth
{
    m = quadOf(m, Look.Boxes);
    raster m
    each fragment ItemInput i
    {
        merge float(rowOf(Look.Boxes, drawnTriangle / 2) + 1) into wallRow;
    }
}

/// Row n's quad where the ray through pixel `at` meets it: from the quad's middle, and the world point.
float2 localAt(uint n, float2 at, float2 size, Eye eye, out float3 world)
{
    Aim a = { eye.position, lookingThrough(at, size, eye), at };
    float t;
    float2 p = crossing(a, n, t);
    world = a.from + a.way * t;
    Rectangle box = laidBoxes[n];
    return worlds[n].world().place.undo(p) - (box.min + box.max) * 0.5;
}

/// The boxes' colour and world point, a thread a pixel: rebuilt from the row the draw left there, along the pixel's ray
/// (crossing, hit.xs), the softness from its neighbours' rays, since compute has no fwidth.
system boxShade after boxQuads each pixel px in wallColour
{
    float r = wallRow[px.at];
    if (r < 0.5)
        return;
    uint n = uint(r) - 1;
    float2 size = px.canvas.size;
    Eye eye = eyeOn(size);
    float2 at = float2(px.at);
    float3 world, unused;
    Drawn d;
    // The draw keeps whole quads (a discard would make every fragment dearer); a rounded corner cut away shows the
    // parent, met again in its own plane.
    for (uint up = 0; up < 4; up++)
    {
        d.row = n;
        d.v = shows[n];
        d.size = laidBoxes[n].size();
        d.p = localAt(n, at, size, eye, world);
        float2 dx = localAt(n, at + float2(1, 0), size, eye, unused) - d.p;
        float2 dy = localAt(n, at + float2(0, 1), size, eye, unused) - d.p;
        d.aa = max(length(abs(dx) + abs(dy)), 1e-3);
        if (d.v.kind == Kind.Root || Box(d.size, 5).measured(d.p).filled(d.aa) > 0.02)
            break;
        n = parentOf[n];
    }
    px.value = boxShaded(d);
    wallWorld[px.at] = float4(world, 1);
}

float4 boxShaded(Drawn d)
{
    colour c = colour(0.06, 0.07, 0.09);
    if (d.v.kind != Kind.Root)
    {
        Measured box = Box(d.size, 5).measured(d.p);
        // Bold stripes running across it, so what each leaf does to what is under it shows.
        colour under = toneOf(d.v.level);
        c = under.brightened(0.45);
        c.paint(Stripes(13).moved(float2(time * 9, 0)).filled(d.p, d.aa), under.brightened(1.55));
        c.paint(box.outlined(1, d.aa), under.brightened(1.8));
    }
    return lit(d, c);
}

// ---- Captions: added -------------------------------------------------------------------------------------------------

system captionQuads after boxShade launch row page in captionPages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Captions) in wallDepth
{
    m = quadOf(m, Look.Captions);
    raster m
    each fragment ItemInput i
    {
        merge captionLook(i) into wallColour with blend add;
    }
}

float4 captionLook(ItemInput i)
{
    Drawn d = drawnOf(Look.Captions, i);
    Label words = Label(captionOf(d.v, clockOf(d.v)), CaptionHeight * d.size.y / (CaptionHeight + 4));
    colour hue = colours.oklch(0.82, 0.16, frac(d.p.x / 90 - time * 0.4 + float(d.v.tower) * 0.13));
    return lit(d, hue).withAlpha(words.filled(d.p, d.aa));
}

// ---- Buttons: mixed --------------------------------------------------------------------------------------------------

system buttonQuads after captionQuads launch row page in buttonPages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Buttons) in wallDepth
{
    m = quadOf(m, Look.Buttons);
    raster m
    each fragment ItemInput i
    {
        merge buttonLook(i) into wallColour with blend mix;
    }
}

float4 buttonLook(ItemInput i)
{
    Drawn d = drawnOf(Look.Buttons, i);
    // A third opaque blue glass (solid while held) with a solid white rim and words: the stripes behind it show through,
    // dimmed. Pressed, its count of presses in place of GO.
    Measured glass = Box(d.size, 8).measured(d.p);
    float presses = valueOr(d.row, 0);
    Label words = Label(presses > 0 ? text("").appended(uint(presses)) : text("GO"), 22);
    colour c = colours.transparent;
    c.paint(glass.filled(d.aa), colour(0.1, 0.3, 1.0, held(d.row) ? 0.84 : 0.35));
    c.paint(glass.outlined(2, d.aa), colours.white);
    c.paint(words.filled(d.p, d.aa), colours.white);
    return lit(d, c);
}

// ---- Swatches: multiplied --------------------------------------------------------------------------------------------

system swatchQuads after buttonQuads launch row page in swatchPages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Swatches) in wallDepth
{
    m = quadOf(m, Look.Swatches);
    raster m
    each fragment ItemInput i
    {
        merge swatchLook(i) into wallColour with blend mul;
    }
}

float4 swatchLook(ItemInput i)
{
    Drawn d = drawnOf(Look.Swatches, i);
    // A strong colour, cycling: the stripes under it keep their light and dark but take its colour.
    // Cycling until clicked; each click steps it an eighth round and holds it there.
    float hue = random(uint3(d.v.tower, d.v.level, 3)) + (touched(d.row) ? valueOr(d.row, 0) : time * 0.2);
    colour stain = colours.oklch(0.75, 0.25, frac(hue)).brightened(2.2);
    return colours.white.painted(Box(d.size, 24).filled(d.p, d.aa), lit(d, stain));
}

// ---- Meters: premultiplied -------------------------------------------------------------------------------------------

system meterQuads after swatchQuads launch row page in meterPages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Meters) in wallDepth
{
    m = quadOf(m, Look.Meters);
    raster m
    each fragment ItemInput i
    {
        merge meterLook(i) into wallColour with blend premultiplied;
    }
}

float4 meterLook(ItemInput i)
{
    Drawn d = drawnOf(Look.Meters, i);
    float full = meterFull(d.row, d.v);
    float r = d.size.y * 0.5;
    float track = Box(d.size, r).filled(d.p, d.aa);
    float fill = Box(float2(d.size.x * full, d.size.y), r).moved(float2(d.size.x * (full - 1) * 0.5, 0)).filled(d.p, d.aa);
    // A knob at the fill's end: a slider, to drag.
    float knob = Circle(r * (held(d.row) ? 1.0 : 0.8)).moved(float2(clamp(d.size.x * (full - 0.5), r - d.size.x * 0.5, d.size.x * 0.5 - r), 0))
        .filled(d.p, d.aa);
    // Premultiplied: the track covers half, normally; the fill adds its light on top (alpha 0: nothing taken from under
    // it).
    float4 under = colours.black.withAlpha(0.75) * track;
    float4 glow = float4(lit(d, colour(0.6, 1.4, 0.3)).rgb * fill, 0);
    return lerp(under * (1 - fill) + glow, colours.white, knob);
}

// ---- Toggles: subtracted ---------------------------------------------------------------------------------------------

system toggleQuads after meterQuads launch row page in togglePages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Toggles) in wallDepth
{
    m = quadOf(m, Look.Toggles);
    raster m
    each fragment ItemInput i
    {
        merge toggleLook(i) into wallColour with blend sub;
    }
}

float4 toggleLook(ItemInput i)
{
    Drawn d = drawnOf(Look.Toggles, i);
    bool on = toggleOn(d.row, d.v);
    float r = d.size.y * 0.5;
    float knobAt = d.size.x * 0.5 - r;
    // On takes the red and blue out (the stripes go green), off takes most of the red (they go teal); the knob takes
    // everything, a black hole.
    colour c = (on ? colour(0.8, 0.0, 0.8) : colour(0.8, 0.0, 0.0)).withAlpha(Box(d.size, r).filled(d.p, d.aa));
    c.paint(Circle(r * 0.7).moved(float2(on ? knobAt : -knobAt, 0)).filled(d.p, d.aa), colours.white);
    return lit(d, c);
}
