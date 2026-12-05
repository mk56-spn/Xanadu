// Images of other sizes than the item's box. `palette` is fixed (64 × 64) and the material's:
// a system paints it once a frame, however many items show the stack, and every item reads it.
// `glow` is a quarter of the box: soft blobs worked out a texel at a time over it
// (each pixel g in glow), each texel standing for 4 × 4 pixels. `shown` is the box: sharp
// rings drawn at full size over the glow, read back at a quarter. A waving band of triangles is
// drawn straight onto the frame after them, its shade reading the glow by name at the pixel's
// texel. `coarse` presents the glow alone, stretched over the box.
import xanadu;

image float4 palette[64, 64];
image float4 glow scale 0.25;
image float4 shown;

/// Show the quarter-size glow alone, stretched over the box.
uniform int coarse = 0;
/// Blobs drifting round the item.
uniform int blobs = 6;

/// One texel of the palette a thread: a ramp of hues, turning on the beat.
system paint each i < 64 * 64 writes palette
{
    uint2 at = uint2(i % 64, i >> 6);
    float shift = floor(beat) * 0.07;
    palette[at] = float4(colours.hotPink.hueShifted(float(at.x) / 64 + shift).rgb * (0.4 + 0.6 * float(at.y) / 63), 1);
}

/// Where blob `k` is, in pixels from the item's centre.
float2 blob(int k, float2 size)
{
    float a = k * TAU / max(blobs, 1) + time * (0.3 + 0.07 * k);
    return float2(cos(a), sin(a * 1.3)) * size * 0.32;
}

system soft each pixel g in glow reads palette
{
    Canvas canvas = g.canvas;
    float field = 0;
    for (int k = 0; k < blobs; k++)
        field += 2600 / (dot(canvas.centred - blob(k, canvas.size), canvas.centred - blob(k, canvas.size)) + 1);
    float4 tone = palette[uint2(uint(saturate(field * 0.25) * 63), uint(saturate(field) * 63))];
    g.value = tone * saturate(field) + float4(colours.midnightBlue.rgb, 1) * (1 - saturate(field));
}

/// A band across the middle, waving.
system sheetDrawn when coarse == 0 once reads glow
{
    ItemVertex corner(uint k)
    {
        ItemVertex v = item.corner(k);
        float2 size = v.rest.size;
        v.position = v.rest.corner + float2(v.uv.x * size.x, size.y * (0.4 + 0.2 * v.uv.y) + sin(v.uv.x * 9 + time * 2.5) * size.y * 0.12);
        return v;
    }
    raster grid(48, 8) of corner

    each fragment ItemInput f
    {
        merge sheetLook(f) into frame;
    }
}

/// The glow under it, turned inside out, in stripes.
float4 sheetLook(ItemInput i)
{
    float4 under = glow[group.pixel / 4];
    float stripe = step(0.5, frac(i.uv.x * 16));
    return float4(1 - under.rgb, 0.8) * stripe;
}

system rings when coarse == 0 each pixel px in shown reads glow
{
    Canvas canvas = px.canvas;
    float4 under = glow[px.at / 4];
    float ring = 0;
    for (int k = 0; k < blobs; k++)
        ring = max(ring, sdf.filled(abs(length(canvas.centred - blob(k, canvas.size)) - 40 - 12 * beats.pulse()) - 2, 1));
    px.value = lerp(under, float4(1, 1, 1, 1), ring);
}

present(glow) when coarse != 0;
present(shown) when coarse == 0;
