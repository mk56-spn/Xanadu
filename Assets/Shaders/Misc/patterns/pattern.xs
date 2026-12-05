// A pattern generator made of real triangles (xanadu.tiling). The motif (motif.slang) is built once
// into a mesh; every frame the GPU lays out the copies a symmetry group makes, keeps those the view
// can see, and one mesh draw shows them all into a 2x supersampled target, each corner moved by its
// copy, bent by the warp and framed, then resolved with smooth anti-aliasing and studio lighting.
import xanadu;

/// The group the copies follow: wallpaper groups, then friezes (a band), then rosettes (round a point).
[Options("p1|p2|pm|pg|cm|pmm|pmg|pgg|cmm|p4|p4m|p4g|p3|p3m1|p31m|p6|p6m|hop|step|sidle|spinning hop|spinning sidle|jump|spinning jump|rosette|dihedral rosette")]
[Default(16)] uniform int symmetryGroup;
/// What one copy is.
[Options("girih star|truchet|leaf|petals")] [Default(0)] uniform int design;
/// How the plane bends once the copies are laid.
[Options("flat|polar|spiral|wave")] [Default(0)] uniform int bend;
/// What tells the copies apart.
[Options("by part|by move|mirrors apart|by cell")] [Default(0)] uniform int colouring;
/// Stage pixels a cell.
[Default(140)] uniform float zoom;
/// Turns a second of the whole view.
[Default(0.015)] uniform float spin;
/// Polar and spiral: cells round the circle. Wave: cells a wave.
[Default(12)] uniform int repeats;
/// Polar and spiral: how far each row leans round.
[Default(0)] uniform float twist;
/// Wave: how far it sways, in cells.
[Default(0.15)] uniform float sway;
/// Rosettes: how many turns.
[Default(7)] uniform int order;
/// Oblong and oblique lattices: how tall a cell is.
[Default(1)] uniform float ratio;
/// Girih: the angle the strands leave each edge at, in radians.
[Default(1.0472)] uniform float contact;
/// How finely each triangle is cut for the bends.
[Default(4)] uniform int detail;
/// How much the copies breathe, in waves out from the middle.
[Default(0)] uniform float bloom;
/// The palette's hue, in turns.
[Default(0.66)] uniform float hue;

const uint PLACES = 64 * 64 * 12;         // tiling.PLACES: 64 x 64 cells, 12 moves each
const float2 VIEW = float2(960, 540);     // half the 1920 x 1080 stage

[Cached] block Motif motif[128];
block Tiles tiles[65535];
[Scale(2)] image float4 hi;

Symmetry rules() { return Symmetry.of(uint(symmetryGroup), uint(order), ratio); }

bool rosette() { return !rules().repeats; }

Framing framing() { return Framing(float2(0), time * spin, rosette() ? zoom * 2.5 : zoom); }

Warp warp() { return Warp(uint(bend), bend == warps.WAVE ? float(repeats) * 0.25 : float(repeats), bend == warps.WAVE ? sway : twist, time); }

/// Picks one move a cell for the Truchet tiles, and breathes the copies out from the middle.
struct Arranged : IArrangement
{
    uint moves;
    bool picked;
    float bloom;
    float clock;

    bool kept(int2 cell, uint move) { return !picked || tiling.Picked(moves, 3).kept(cell, move); }

    Affine arranged(Affine place, int2 cell, uint move, float2 middle)
    {
        if (bloom <= 0)
            return place;
        float s = 1 - 0.6 * saturate(bloom) * (0.5 + 0.5 * sin(clock * 2 - length(middle) * 0.9));
        return Affine.scaled(s, middle).after(place);
    }
};

/// Run inside tiles.lay, below.
system place each i < PLACES reads motif writes tiles
{
    Arranged a = { rules().moves, design == 1, bloom, time };
    tiles.place(i, rules(), motif, warp().domain(framing(), VIEW), a);
}

motif.rebuild(make);
tiles.lay(place);

/// Every copy laid this frame, over the backdrop.
system shown after backdrop launch row at in tiles each meshlet m (126 corners, 42 triangles) counts motif.counts(at.page) reads motif, tiles writes hi
{
    m = motif.placed(m, at, warp(), framing());
    raster m

    each fragment ItemInput f
    {
        merge look(f) into hi;
    }
}

system backdrop once writes hi
{
    ItemVertex corner(uint k) { return item.corner(k); }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge ground(f) into hi;
    }
}

/// The supersampled target resolved into the frame.
system presentHi once reads hi
{
    ItemVertex corner(uint k) { return item.corner(k); }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge resolve(f) into frame;
    }
}

float4 ground(ItemInput i)
{
    float2 p = i.uv * 2 - 1;
    float radial = saturate(1 - dot(p, p) * 0.35);
    float baseHue = design == 2 ? hue - 0.22 : hue + 0.04;
    return colours.oklch(0.14 + 0.04 * radial, 0.028, baseHue);
}

/// Curated OKLCH palette per design and part: (lightness, chroma, hue offset in turns).
float3 swatch(uint part)
{
    switch (design)
    {
        // Girih zellige: deep royal lapis star, Persian turquoise ring, champagne-gold strapwork, obsidian grout, antique gold jewel, sandstone facet.
        case 0:
            return float3[6](
                float3(0.33, 0.125, 0.00),
                float3(0.49, 0.115, -0.12),
                float3(0.87, 0.068, 0.57),
                float3(0.12, 0.018, 0.55),
                float3(0.73, 0.145, 0.55),
                float3(0.63, 0.080, 0.58)
            )[min(part, 5u)];
        // Woven Truchet: midnight slate base, patina turquoise under-ribbon, warm brushed gold over-ribbon, deep bronze grout.
        case 1:
            return float3[6](
                float3(0.23, 0.042, 0.02),
                float3(0.60, 0.120, -0.13),
                float3(0.80, 0.135, 0.56),
                float3(0.11, 0.018, 0.00),
                float3(0.88, 0.080, 0.58),
                float3(0.32, 0.050, 0.02)
            )[min(part, 5u)];
        // Botanical flourish: lit sage-emerald leaf, shaded forest leaf, marigold gold blossom, espresso stem, warm pearl center.
        case 2:
            return float3[6](
                float3(0.62, 0.125, -0.26),
                float3(0.42, 0.095, -0.23),
                float3(0.81, 0.145, 0.56),
                float3(0.14, 0.022, 0.52),
                float3(0.92, 0.065, 0.58),
                float3(0.36, 0.068, -0.22)
            )[min(part, 5u)];
        // Cathedral stained glass: Chartres sapphire ground, deep ruby outer lancet, sunlit amber inner petal, pewter lead came, emerald-turquoise jewel.
        default:
            return float3[6](
                float3(0.25, 0.095, 0.02),
                float3(0.52, 0.185, 0.39),
                float3(0.77, 0.155, 0.56),
                float3(0.11, 0.012, 0.00),
                float3(0.62, 0.145, -0.15),
                float3(0.40, 0.110, 0.00)
            )[min(part, 5u)];
    }
}

float4 look(ItemInput i)
{
    Instance at = tiles[copy];
    uint part = tiling.part(i);
    float3 sw = swatch(part);
    float h = hue + sw.z;
    if (part != 3)
    {
        if (colouring == 1)
            h += float(at.move) / float(rules().moves) * 0.65;
        else if (colouring == 2)
            h += tiling.mirrored(i) ? 0.38 : 0;
        else if (colouring == 3)
            h += 0.28 * random(float2(at.cell));
    }

    // Subtle directional facet variation from each tile's orientation so adjacent copies catch light differently.
    float2 orient = normalize(at.place.carried(float2(1, 0.35)) + 1e-6);
    float facet = dot(orient, float2(-0.55, -0.83));
    float cellTint = (random(float2(at.cell) + float2(7.3, 19.1)) - 0.5) * 0.035;

    float L = sw.x;
    float C = sw.y;
    float across = tiling.across(i);

    if (across < 0)
    {
        // Filled ceramic / glass / botanical tile: inner glaze gradient + subtle facet sheen.
        float2 centered = i.uv * 2 - 1;
        float glow = saturate(1 - length(centered) * 0.72);
        if (part != 3)
        {
            float glassBoost = design == 3 ? 0.16 : 0.075;
            L += (glow - 0.45) * glassBoost + facet * 0.032 + cellTint;
            C *= 0.92 + 0.16 * glow;
        }
    }
    else
    {
        // Woven / stroked ribbon: domed 3D metallic profile + specular ridge + under-crossing cast shadow.
        float dome = sin(across * PI);
        float spec = pow(saturate(sin(clamp(across * 1.16 - 0.06, 0, 1) * PI)), 6);
        float groove = part != 3 && design <= 1 ? 1 - 0.11 * exp(-pow((across - 0.5) * 8.5, 2)) : 1;

        if (part == 3)
        {
            L *= 0.85 + 0.25 * dome;
        }
        else
        {
            L = L * ((0.76 + 0.28 * dome) * groove) + 0.11 * spec + facet * 0.02;
            C *= 0.9 + 0.15 * dome;
        }

        // Girih over-under weaving: darken the under-passing ribbon where it ducks beneath the over-passing one.
        if (design == 0)
        {
            if (tiling.mirrored(i))
            {
                float ao = lerp(0.36, 1, smoothstep(0, 0.42, i.uv.x));
                L *= ao;
                C *= lerp(0.75, 1, smoothstep(0, 0.42, i.uv.x));
            }
            else
            {
                L *= lerp(1.06, 1, smoothstep(0, 0.35, i.uv.x));
            }
        }
    }

    colour c = colours.oklch(clamp(L, 0.04, 0.98), max(C, 0), h);
    return float4(c.rgb, 1);
}

float4 resolve(ItemInput i)
{
    float2 hiSize = ceil(i.rest.size * 2);
    float2 p = i.uv * hiSize;
    // 4-tap supersampling resolve over the 2x target (4x4 tent via bilinear taps).
    float4 c = 0.25 * (
        sampled(hi, p + float2(-0.5, -0.5), hiSize) +
        sampled(hi, p + float2( 0.5, -0.5), hiSize) +
        sampled(hi, p + float2(-0.5,  0.5), hiSize) +
        sampled(hi, p + float2( 0.5,  0.5), hiSize));

    // Gentle studio key light from upper-left and subtle architectural vignette.
    float2 ndc = i.uv * 2 - 1;
    float key = exp(-dot(ndc - float2(-0.22, -0.26), ndc - float2(-0.22, -0.26)) * 0.55);
    float vig = 1 - dot(ndc * float2(0.85, 0.72), ndc * float2(0.85, 0.72)) * 0.22;
    float light = (0.9 + 0.15 * key) * vig;
    float3 rgb = c.rgb * light;
    // Subtle micro-dither to prevent 8-bit banding.
    rgb += (random(i.pixel) - 0.5) * (1.0 / 255.0);
    return float4(saturate(rgb), 1);
}
