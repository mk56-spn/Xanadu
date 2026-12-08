// xanadu.filter: post-processing on a point or a uv, without a picture: each gives a number to multiply or add, or
// a moved uv to read any picture at, so they combine with anything (pictures in xanadu.pictures, the Spine's
// backdrop, any texture).
//
//     c.brighten(filter.vignette(i.screenUv, 0.4));
//     c.rgb += filter.grain(i.pixel, 0.05);
//     float2 push = filter.shockwave(i.pixel, centre, 300 * pop.progress, 40, 20);
module filter;
import xanadu.math;
import xanadu.pixel;
import xanadu.colour;
__exported import xanadu.tonemap;

// ---- On a point or a uv ---------------------------------------------------------

/// Filters on a uv or a pixel, without a picture: they give a number to multiply or add, or a
/// moved uv to read any picture at.
public namespace filter
{
    /// 1 in the middle darkening towards the corners: multiply a colour by it. `strength` 0 none,
    /// 1 black corners; `softness` how gradual (0 a hard ring, 1 from the very middle).
    public float vignette(float2 uv, float strength = 0.5, float softness = 0.5)
    {
        float d = length(uv - 0.5) * 1.41421356;
        return 1.0 - strength * smoothstep(1.0 - softness, 1.0 + softness * 0.2, d);
    }

    /// Film grain: a fresh random -amount..amount per pixel every frame; add it to a colour's rgb.
    public float grain(float2 pixel, float amount = 0.05)
    {
        return (random(float3(floor(pixel), floor(time * 60.0))) * 2.0 - 1.0) * amount;
    }

    /// Dark lines across every `spacing` pixels, as an old screen's: 1 on a line's middle, 1 -
    /// `depth` between; multiply a colour by it.
    public float scanlines(float2 pixel, float spacing = 3.0, float depth = 0.3)
    {
        return 1.0 - depth * (0.5 - 0.5 * cos(TAU * pixel.y / max(spacing, 1.0)));
    }

    /// A uv bent outwards like an old curved screen (barrel distortion): read a picture there.
    /// `amount` about 0.05..0.3; outside 0..1 the screen has ended (filter.inside).
    public float2 curved(float2 uv, float amount)
    {
        float2 c = uv * 2.0 - 1.0;
        c *= 1.0 + amount * dot(c, c) * float2(c.y * c.y, c.x * c.x) * 0.5 + amount * 0.25 * dot(c, c);
        return c * 0.5 + 0.5;
    }

    /// A uv through a lens: `amount` above 0 bulges it outwards (fisheye), below 0 pinches it in.
    public float2 lens(float2 uv, float amount)
    {
        float2 c = uv - 0.5;
        float r2 = dot(c, c);
        return 0.5 + c * (1.0 + amount * r2 + amount * r2 * r2);
    }

    /// 1 when `uv` is on the picture (0..1 both ways), 0 off it, its edge smoothed over `soft` of the uv.
    public float inside(float2 uv, float soft = 0.002)
    {
        float2 d = min(uv, 1.0 - uv);
        return smoothstep(-soft, soft, min(d.x, d.y));
    }

    /// How far to push a pixel for a ring of distortion `radius` pixels out from `centre`,
    /// `width` thick, pushing outwards by up to `strength` pixels: a shockwave. Grow the radius
    /// with a clip; add the push to the pixel (or push / size to a uv) and read there.
    public float2 shockwave(float2 pixel, float2 centre, float radius, float width, float strength)
    {
        float2 to = pixel - centre;
        float d = length(to);
        float x = (d - radius) / max(width, 1e-3);
        float ring = exp(-x * x * 4.0) * x;
        return d > 1e-3 ? -to / d * ring * strength : float2(0.0);
    }

    /// How far to push a pixel seen through a slab of glass with a rounded rim (liquid glass):
    /// flat on top, the rim `bevel` pixels wide dropping to the edge like a quarter circle, so the
    /// view bends most right at the edge (by `strength` pixels) and not at all on the flat. `d` and
    /// `outward` are the shape's distance and outward direction there (distance, outward). Add the
    /// push to the pixel and read there: a positive strength pulls what lies past the edge in over
    /// the rim, as a thick lens does; a negative one pushes the inside out.
    public float2 glassRim(float d, float2 outward, float bevel, float strength)
    {
        float t = 1.0 - saturate(-d / max(bevel, 1e-5)); // 1 on the edge, 0 where the flat starts
        float drop = 1.0 - sqrt(saturate(1.0 - t * t));  // how far the rim has fallen from the top
        return outward * strength * drop;
    }

    /// How far to push a pixel for wavering heat over a fire or a road: noise-free, cheap sines,
    /// `strength` pixels at most, rising as `time` goes.
    public float2 heatHaze(float2 pixel, float strength = 2.0, float scale = 40.0)
    {
        float2 p = pixel / max(scale, 1e-3);
        return float2(sin(p.y * 2.1 + time * 5.3) + sin(p.y * 3.7 - time * 3.1) * 0.5,
                      cos(p.x * 1.7 + time * 4.3) * 0.3) * strength * 0.6;
    }

    /// A uv as if seen through rippling water round `centre` (uv): rings `spacing` of the uv apart,
    /// moving out at `speed`, pushing by up to `strength` of the uv.
    public float2 ripple(float2 uv, float2 centre, float spacing = 0.05, float speed = 0.1, float strength = 0.005)
    {
        float2 to = uv - centre;
        float d = length(to);
        float wave = sin((d - time * speed) * TAU / max(spacing, 1e-4));
        return uv + (d > 1e-5 ? to / d : float2(0.0)) * wave * strength;
    }

    /// The 8×8 ordered-dither threshold (Bayer's matrix) for a pixel, in 0..1: compare a value
    /// against it for a regular cross-hatched dither, as old consoles did.
    public float bayer(float2 pixel)
    {
        // Bayer's index by interleaving the bits of x ^ y and y, reversed.
        uint2 p = uint2(floor(pixel)) & 7u;
        uint x = p.x ^ p.y;
        uint y = p.y;
        uint v = ((x & 1u) << 5) | ((y & 1u) << 4) | ((x & 2u) << 2) | ((y & 2u) << 1) | ((x & 4u) >> 1) | ((y & 4u) >> 2);
        return (float(v) + 0.5) / 64.0;
    }

    /// Jimenez's interleaved gradient noise for a pixel, 0..1: a fine dither that hides banding
    /// and averages away over a few frames (pass a frame count as `frame` to move it).
    public float ign(float2 pixel, float frame = 0.0)
    {
        pixel += 5.588238 * frame;
        return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    }

    /// A uv torn by digital glitches: horizontal bands jump sideways, `amount` 0..1 how many and
    /// how far, new ones `rate` times a second. Read the picture there (and split its colours
    /// for the full look): behind.split(filter.glitch(uv, 0.5), float2(6, 0)).
    public float2 glitch(float2 uv, float amount = 0.5, float rate = 15.0)
    {
        float tick = floor(time * rate);
        float band = floor(uv.y * (8.0 + 24.0 * random(float2(tick, 1.0))));
        float r = random(float2(band, tick));
        float shift = r < amount * 0.4 ? (random(float2(band, tick + 7.0)) - 0.5) * 0.2 * amount : 0.0;
        // Now and then a blocky stutter: the band snaps to a coarse grid.
        float2 moved = uv + float2(shift, 0.0);
        if (r < amount * 0.1)
            moved.x = floor(moved.x * 24.0) / 24.0;
        return moved;
    }

    // ---- Print looks ----------------------------------------------------------

    /// Halftone: how much ink a printed dot screen lays at `pixel` for an `ink` of 0 (paper) to 1
    /// (solid), dots on a grid `size` pixels apart turned by `angle` (45° by default, as presses
    /// print black). Paint ink colour by it: c.paint(filter.halftone(i.pixel, 1 - c.luminance()), colours.black).
    public float halftone(float2 pixel, float ink, float size = 8.0, float angle = 0.785398)
    {
        float2 p = rotate(pixel, -angle);
        float2 local = p - size * round(p / size);
        // The dot whose area is `ink` of the cell: r = size·√(ink/π), grown past the cell's corners at the top end.
        float r = size * sqrt(saturate(ink) / PI) * (1.0 + 0.2 * saturate(ink));
        float d = length(local) - r;
        float w = max(fwidth(d), 1e-4) * 0.75;
        return 1.0 - smoothstep(-w, w, d);
    }

    /// 8-bit micro-dither offset in `[-0.5/255, +0.5/255]` for `pixel`, breaking smooth gradient banding.
    public float dither8(float2 pixel) => (random(pixel) - 0.5) / 255.0;

    /// Jorge Jimenez's 13-tap box-tent downsample filter (Call of Duty: Advanced Warfare) from `src` (`srcSize`) to
    /// destination pixel `at` (`dstSize`). Suppresses fireflies and sub-pixel shimmer on bright edges.
    public float4 jimenez(RWTexture2D<float4> src, uint2 at, uint2 srcSize, uint2 dstSize)
    {
        float2 c = (float2(at) + 0.5) * float2(srcSize) / float2(dstSize) - 0.5;
        int2 maxP = int2(srcSize) - 1;
        int2 p0 = clamp(int2(round(c)), int2(0), maxP);
        int2 pL = clamp(p0 + int2(-1, 0), int2(0), maxP), pR = clamp(p0 + int2(1, 0), int2(0), maxP);
        int2 pU = clamp(p0 + int2(0, -1), int2(0), maxP), pD = clamp(p0 + int2(0, 1), int2(0), maxP);
        int2 pLL = clamp(p0 + int2(-2, 0), int2(0), maxP), pRR = clamp(p0 + int2(2, 0), int2(0), maxP);
        int2 pUU = clamp(p0 + int2(0, -2), int2(0), maxP), pDD = clamp(p0 + int2(0, 2), int2(0), maxP);
        float4 a = src[uint2(pLL.x, pUU.y)], b = src[uint2(p0.x, pUU.y)], d = src[uint2(pRR.x, pUU.y)];
        float4 e = src[uint2(pL.x, pU.y)], f = src[uint2(pR.x, pU.y)];
        float4 g = src[uint2(pLL.x, p0.y)], h = src[uint2(p0.x, p0.y)], i = src[uint2(pRR.x, p0.y)];
        float4 j = src[uint2(pL.x, pD.y)], k = src[uint2(pR.x, pD.y)];
        float4 l = src[uint2(pLL.x, pDD.y)], m = src[uint2(p0.x, pDD.y)], n = src[uint2(pRR.x, pDD.y)];
        return (e + f + j + k) * 0.125
             + (a + b + g + h + b + d + h + i + g + h + l + m + h + i + m + n) * 0.03125;
    }

    /// Pen hatching: how much ink lines lay at `pixel` for an `ink` of 0 (blank) to 1 (dark): one
    /// set of strokes `spacing` apart for light shading, a second across them past a third, a third
    /// past two thirds. Wobbles a little, like a hand.
    public float hatched(float2 pixel, float ink, float spacing = 7.0, float width = 1.2)
    {
        float lines = 0.0;
        float3 angles = float3(0.785398, -0.785398, 0.0);
        for (int k = 0; k < 3; k++)
        {
            float start = float(k) / 3.0;
            if (ink <= start)
                break;
            float2 p = rotate(pixel, angles[k]);
            float wobble = sin(p.x * 0.05 + float(k) * 2.0) * 1.2;
            float off = abs(p.y + wobble - spacing * round((p.y + wobble) / spacing));
            float strength = saturate((ink - start) * 3.0);
            lines = max(lines, (1.0 - smoothstep(width * 0.5 * strength, width * 0.5 * strength + 0.8, off)) * saturate(strength * 2.0));
        }
        return lines;
    }
}

public extension float4
{
    /// Cuts each channel to `levels` steps, dithered by Bayer's pattern at `pixel` so the steps
    /// cross-hatch into each other instead of banding: retro palettes and 1-bit looks.
    [mutating] public void dither(float2 pixel, float levels = 2.0) => this = dithered(pixel, levels);

    /// A copy cut to `levels` steps per channel, dithered by Bayer's pattern at `pixel`.
    public float4 dithered(float2 pixel, float levels = 2.0)
    {
        float n = max(levels - 1.0, 1.0);
        float t = filter.bayer(pixel) - 0.5;
        return float4(floor(saturate(this.rgb) * n + 0.5 + t) / n, this.a);
    }

    /// The faintest dither to hide banding in a smooth gradient (a fraction of one 8-bit step),
    /// by interleaved gradient noise at `pixel`.
    [mutating] public void deband(float2 pixel) => this.rgb += (filter.ign(pixel) - 0.5) / 255.0;

    /// A copy with the faintest dither added to hide banding.
    public float4 debanded(float2 pixel) { float4 r = this; r.deband(pixel); return r; }
}

