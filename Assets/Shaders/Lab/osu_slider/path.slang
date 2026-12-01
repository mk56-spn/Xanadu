// 1,000 osu!lazer slider bodies in the render graph over a 1080p playfield.
// Mirrors osu.Game.Rulesets.Osu.Skinning:
//   - SliderPath + SnakingSliderBody: `bakePoints` caches fixed polyline vertices + unit tangents
//     once (2 segments for sharp chevrons, 20 for smooth curves); snaking clips onto fixed vertices
//     so corners never wobble or bump.
//   - DrawableSliderPath (Default / Argon / Legacy): `bakeRamp` caches an 8-combo 2D ColourAt LUT.
//   - SmoothPath (osu.Framework): `core(frame)` rasterizes 3D tent + round-join/endcap meshes in a
//     single [Opaque] [OrderDepth] [MeshDraw] pass directly onto the 4x MSAA frame, front-to-back
//     for full Early-Z / Hi-Z, followed by an Early-Z-culled `backdrop(frame)` pass.
import xanadu;

static const uint SLIDERS = 1000;
static const uint SEGS_PER = 20;
static const uint PTS_PER = SEGS_PER + 1;
static const uint TOTAL_PTS = SLIDERS * PTS_PER;
static const uint RAMP_WIDTH = 256;
static const uint COMBOS = 8;

/// Static per-slider metadata, cached until uniforms change.
struct SliderInfo
{
    float radius;
    uint segCount;
    uint combo;
    float phase;
};

[Cached] [Size(SLIDERS)] List<SliderInfo> sliders;
/// .xy = fixed polyline point in stage units, .zw = precomputed unit tangent of outgoing segment.
[Cached] [Size(TOTAL_PTS)] List<float4> points;
[Cached] [Size(RAMP_WIDTH, COMBOS)] Image<float4> ramp;

/// 0 = Default (lazer Triangles), 1 = Argon, 2 = Legacy.
[Default(0)] uniform int skin;
/// Number of sliders to draw (1..1000).
[Default(1000)] uniform int count;
/// Animate snaking in and out like SnakingSliderBody.
[Default(0)] uniform bool snake;
/// Base PathRadius in 1080p pixels.
[Default(24)] uniform float radius;
/// DrawableSliderPath.BorderSize (1 is standard).
[Default(1)] uniform float borderSize;

// osu!lazer constants from DrawableSliderPath, ArgonMainCirclePiece, OsuHitObject, LegacySliderBody.
static const float BORDER_PORTION = 0.128;
static const float GRADIENT_PORTION = 1 - BORDER_PORTION;
static const float ARGON_BORDER = (128 * (2.0 / 58)) * 2.5 / ((128 - (128 * (2.0 / 58)) * 4) * 0.5);
static const float LEGACY_SHADOW = 5.0 / 64.0;
static const float LEGACY_BORDER = 0.1875;

/// Integer hash to [0, 1).
float hash01(uint n)
{
    n = (n ^ 61u) ^ (n >> 16);
    n *= 9u;
    n = n ^ (n >> 4);
    n *= 0x27d4eb2du;
    n = n ^ (n >> 15);
    return float(n & 0x00ffffffu) / float(0x01000000u);
}

/// 4 classic osu! slider curve archetypes in local [-1, 1] units.
float2 sliderShape(uint kind, float t)
{
    if (kind == 0)
    {
        // Self-overlapping ribbon loop.
        float u = lerp(-2.65, 2.65, t);
        return float2((u * 0.46 - sin(u) * 0.98) * 0.95, -cos(u) * 0.62);
    }
    if (kind == 1)
    {
        // Sweeping S-curve.
        float x = lerp(-0.95, 0.95, t);
        float y = sin((t - 0.5) * TAU) * 0.48;
        return float2(x, y);
    }
    if (kind == 2)
    {
        // Perfect-circle C-arc.
        float a = lerp(-2.1, 2.1, t);
        return float2(sin(a), -cos(a) + 0.25) * 0.72;
    }
    // Sharp-bend (red-anchor) chevron.
    float2 p0 = float2(-0.9, 0.4);
    float2 p1 = float2(0, -0.55);
    float2 p2 = float2(0.9, 0.4);
    return t < 0.5 ? lerp(p0, p1, t * 2) : lerp(p1, p2, (t - 0.5) * 2);
}

/// Places slider `id` at parameter `t` in height-normalized 16:9 stage coordinates.
float2 sliderPoint(uint id, float t)
{
    uint kind = id & 3u;
    float2 p = sliderShape(kind, t);

    float angle = hash01(id * 7u + 1u) * TAU;
    float c = cos(angle);
    float s = sin(angle);
    float2 rotated = float2(p.x * c - p.y * s, p.x * s + p.y * c);

    float span = lerp(0.14, 0.26, hash01(id * 7u + 2u));
    float2 centre = float2(
        lerp(-1.62, 1.62, hash01(id * 7u + 3u)),
        lerp(-0.86, 0.86, hash01(id * 7u + 4u)));
    return centre + rotated * span;
}

/// SnakingSliderBody start/end progress for a slider with cached `phase`.
float2 snakeRange(float phase)
{
    if (!snake)
        return float2(0, 1);

    float cycle = frac(time * 0.24 + phase);
    float start = smoothstep(0.55, 0.9, cycle);
    float end = smoothstep(0.05, 0.4, cycle);
    return float2(start, end);
}

/// Caches per-slider metadata once (only re-runs when uniforms change).
[Pass(over: SLIDERS)]
void bakeSliders(uint id)
{
    SliderInfo info;
    info.radius = max(radius, 2) * lerp(0.82, 1.18, hash01(id * 7u + 6u));
    info.segCount = (id & 3u) == 3u ? 2u : SEGS_PER;
    info.combo = id % COMBOS;
    info.phase = hash01(id * 7u + 5u);
    sliders[id] = info;
}

/// Caches fixed polyline vertices and unit segment tangents for all 1,000 sliders.
[Pass(over: TOTAL_PTS)]
void bakePoints(uint i)
{
    uint id = i / PTS_PER;
    uint pt = i % PTS_PER;
    uint segCount = (id & 3u) == 3u ? 2u : SEGS_PER;
    float invSegs = 1.0 / float(segCount);

    uint clamped = min(pt, segCount);
    float2 p = sliderPoint(id, float(clamped) * invSegs);
    uint seg = min(pt, segCount - 1u);
    float2 p0 = sliderPoint(id, float(seg) * invSegs);
    float2 p1 = sliderPoint(id, float(seg + 1u) * invSegs);
    float2 d = p1 - p0;
    float len = length(d);
    float2 tan = len > 1e-5 ? d / len : float2(1, 0);
    points[i] = float4(p, tan);
}

/// osu.Framework Color4Extensions.Darken(amount): divides RGB by (1 + amount).
float3 darken(float3 c, float amount) { return c / (1 + amount); }

/// LegacySliderBody.lighten(color, amount): softens strong colours toward white.
float3 legacyLighten(float3 c, float amount)
{
    float a = amount * 0.5;
    return min(float3(1), c * (1 + 0.5 * a) + a);
}

/// 8 vibrant osu! combo colours.
float3 comboAccent(uint combo)
{
    static const float HUES[8] = { 0.92, 0.55, 0.08, 0.34, 0.77, 0.14, 0.98, 0.46 };
    return colours.hsv(HUES[combo & 7u], 0.8, 1).rgb;
}

/// Bakes DrawableSliderPath.ColourAt(position) for all 8 combo colours into a cached 256x8 LUT.
[Pass(over: RAMP_WIDTH * COMBOS)]
void bakeRamp(uint i)
{
    uint x = i % RAMP_WIDTH;
    uint combo = i / RAMP_WIDTH;
    float pos = float(x) / (RAMP_WIDTH - 1);
    float3 accent = comboAccent(combo);
    float3 borderCol = float3(1);
    float aa = 0.65 / max(radius, 2);

    float4 result = float4(0);
    if (skin == 1)
    {
        float b = ARGON_BORDER * max(borderSize, 0);
        float4 inner = float4(darken(accent, 4), 1);
        float4 rim = float4(accent, 1);
        float mixRim = b > 0 ? 1 - smoothstep(b - aa, b + aa, pos) : 0;
        result = lerp(inner, rim, mixRim);
    }
    else if (skin == 2)
    {
        float4 shadow = float4(0, 0, 0, 0.25);
        float4 outerCol = float4(darken(accent, 0.1), 0.7);
        float4 innerCol = float4(legacyLighten(accent, 0.5), 0.7);
        float bodyT = saturate((pos - LEGACY_BORDER) / max(1 - LEGACY_BORDER, 1e-4));
        float4 body = lerp(outerCol, innerCol, bodyT);
        float4 rim = float4(borderCol, 1);

        float shadowT = saturate(pos / LEGACY_SHADOW);
        float4 shadowCol = lerp(float4(0), shadow, shadowT);

        float intoRim = smoothstep(LEGACY_SHADOW - aa, LEGACY_SHADOW + aa, pos);
        float intoBody = smoothstep(LEGACY_BORDER - aa, LEGACY_BORDER + aa, pos);
        result = lerp(lerp(shadowCol, rim, intoRim), body, intoBody);
    }
    else
    {
        float b = BORDER_PORTION * max(borderSize, 0);
        float p = max(pos - b, 0);
        float alpha = 0.8 - (0.8 - 0.3) * saturate(p / GRADIENT_PORTION);
        float4 body = float4(accent, alpha);
        float4 rim = float4(borderCol, 1);
        float mixRim = b > 0 ? 1 - smoothstep(b - aa, b + aa, pos) : 0;
        result = lerp(body, rim, mixRim);
    }

    ramp[uint2(x, combo)] = result;
}
