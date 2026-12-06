// The rows in 3D, a draw a material. grow files every row under its material (lookRows); each draw is a mesh draw over
// its own rows only, 32 a workgroup, as many workgroups as the GPU counted (pageLooks), each row a quad standing `rise`
// pixels a level out of the wall:
//
//   boxes     opaque: the root and every container, into colour, world and depth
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
    m.corner.local = uv * box.size();
    uint first = (t / 2) * 4;
    m.triangle = (t & 1) == 0 ? uint3(first, first + 1, first + 2) : uint3(first + 1, first + 3, first + 2);
    return m;
}

/// What a shade needs of the row it draws: which, what it shows, its size, where it is in it, the pixel's softness.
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
float3 lit(Drawn d, float3 rgb) => d.row == pickedRow() ? lerp(rgb, float3(1, 0.82, 0.3), 0.55) : rgb;

// ---- Boxes: opaque ---------------------------------------------------------------------------------------------------

system boxQuads after touch launch row page in boxPages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Boxes) out wallDepth
{
    m = quadOf(m, Look.Boxes);
    raster m
    each fragment ItemInput i
    {
        WallTexel t = boxLook(i);
        merge t.colour into wallColour;
        merge t.world into wallWorld;
    }
}

WallTexel boxLook(ItemInput i)
{
    Drawn d = drawnOf(Look.Boxes, i);
    float3 rgb = float3(0.06, 0.07, 0.09);
    if (d.v.kind != Kind.Root)
    {
        float3 under = toneOf(d.v.level);
        if (boxCover(d.p, d.size, 5, d.aa) <= 0.02)
            discard;
        // Bold stripes running across it, so what each leaf does to what is under it shows.
        float stripe = saturate(0.5 + 0.5 * sin((d.p.x + d.p.y) * 0.35 - time * 3) / max(d.aa * 0.35, 0.2));
        rgb = under * (0.45 + 1.1 * stripe);
        rgb = lerp(rgb, under * 1.8 + 0.06, 1 - boxCover(d.p - 1, d.size - 2, 4, d.aa));
    }
    WallTexel o;
    o.colour = float4(lit(d, rgb), 1);
    o.world = float4(i.world, 1);
    return o;
}

// ---- Captions: added -------------------------------------------------------------------------------------------------

system captionQuads after boxQuads launch row page in captionPages each meshlet m (128 corners, 64 triangles) counts countsOf(Look.Captions) in wallDepth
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
    float cover = textCover(captionOf(d.v, clockOf(d.v)), d.p - d.size * 0.5, CaptionHeight * d.size.y / (CaptionHeight + 4), d.aa);
    float3 rgb = colours.oklch(0.82, 0.16, frac(d.p.x / 90 - time * 0.4 + float(d.v.tower) * 0.13)).rgb;
    return float4(lit(d, rgb), cover);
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
    // A third opaque blue glass with a solid white rim and words: the stripes behind it show through, dimmed.
    float glass = boxCover(d.p, d.size, 8, d.aa);
    float rim = glass * (1 - boxCover(d.p - 2, d.size - 4, 6, d.aa));
    // Pressed: solid while held, and its count of presses in place of GO.
    float presses = valueOr(d.row, 0);
    Text label = presses > 0 ? text("").appended(uint(presses)) : text("GO");
    float words = textCover(label, d.p - d.size * 0.5, 22, d.aa);
    if (held(d.row))
        glass = glass * 2.4;
    float3 rgb = lerp(float3(0.1, 0.3, 1.0), float3(1), max(rim, words));
    return float4(lit(d, rgb), max(glass * 0.35, max(rim, words)));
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
    float3 stain = colours.oklch(0.75, 0.25, frac(hue)).rgb * 2.2;
    return float4(lerp(float3(1), lit(d, stain), boxCover(d.p, d.size, 24, d.aa)), 1);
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
    float track = boxCover(d.p, d.size, r, d.aa);
    float fill = boxCover(d.p, float2(d.size.x * full, d.size.y), r, d.aa);
    // The track covers half, normally; the fill adds its light on top (glow 1: nothing taken from under it).
    float4 under = float4(float3(0.0), 0.75) * track;
    float4 glow = float4(lit(d, float3(0.6, 1.4, 0.3)) * fill, 0);
    // A knob at the fill's end: a slider, to drag.
    float knob = saturate(0.5 - (length(d.p - float2(clamp(d.size.x * full, r, d.size.x - r), r)) - r * (held(d.row) ? 1.0 : 0.8)) / d.aa);
    return lerp(under * (1 - fill) + glow, float4(1, 1, 1, 1), knob);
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
    float body = boxCover(d.p, d.size, r, d.aa);
    float knob = saturate(0.5 - (length(d.p - float2(on ? d.size.x - r : r, r)) - r * 0.7) / d.aa);
    // On takes the red and blue out (the stripes go green), off takes most of the red (they go teal); the knob takes
    // everything, a black hole.
    float3 taken = on ? float3(0.8, 0.0, 0.8) : float3(0.8, 0.0, 0.0);
    return float4(lit(d, lerp(taken, float3(1), knob)), max(body, knob));
}
