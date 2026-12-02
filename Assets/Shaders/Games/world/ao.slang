// Screen-space ambient occlusion at half size (rotated Vogel taps over the G-buffer's world points), blurred both
// ways by depth and normal, as the arena does it; and the land's own shadow, marched through the baked height toward
// the sun at the same half size, so hills and mountains darken the valleys at the ends of the day.

/// How strongly ambient occlusion darkens crevices and corners (0 off, 1 default, up to 2 heavy).
[Default(1.0)] uniform float aoStrength;

[Scale(0.5)] Image<float> aoRaw;
[Scale(0.5)] Image<float> aoTemp;
[Scale(0.5)] Image<float> ao;
[Scale(0.5)] Image<float> landShadow;

static const float AoWorldRadius = 46.0;
static const uint AoTaps = 12;

float effectiveAo() => menuState.aoOff != 0u ? 0.0 : aoStrength;

/// Interleaved gradient noise 0..1 for temporally stable, low-discrepancy per-pixel rotation.
float ign(float2 p) => frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));

[Pixels(over: aoRaw)]
void computeAo(ItemInput i, Canvas canvas)
{
    uint2 halfSize = uint2(ceil(canvas.size * 0.5));
    if (any(group.pixel >= halfSize))
        return;
    uint2 fullSize = uint2(canvas.size);
    uint2 at = min(group.pixel * 2u, fullSize - 1u);
    float4 world = gWorld[at];
    float strength = effectiveAo();
    if (world.w <= 0.5 || strength <= 0.0)
    {
        aoRaw[group.pixel] = 1.0;
        return;
    }

    float3 p = world.xyz;
    float3 n = normalize(gNormal[at].xyz);
    Eye eye = eyeOn(canvas.size);
    float viewZ = max(eye.viewed(p).z, 8.0);
    // Project world-space AO radius to screen pixels, clamped for cache locality.
    float pxRadius = clamp(AoWorldRadius * eye.focal / viewZ, 5.0, 52.0);
    float spin = ign(float2(group.pixel)) * TAU;

    float occ = 0.0;
    float weightSum = 0.0;
    for (uint k = 0; k < AoTaps; k++)
    {
        float f = (float(k) + 0.5) / float(AoTaps);
        float r = sqrt(f) * pxRadius;
        float angle = float(k) * 2.39996323 + spin;
        int2 q = int2(at) + int2(round(float2(cos(angle), sin(angle)) * r));
        if (q.x < 0 || q.y < 0 || q.x >= int(fullSize.x) || q.y >= int(fullSize.y))
            continue;
        float4 sw = gWorld[uint2(q)];
        if (sw.w <= 0.5)
            continue;
        float3 v = sw.xyz - p;
        float d2 = dot(v, v);
        if (d2 < 1.0 || d2 > AoWorldRadius * AoWorldRadius * 2.25)
            continue;
        float d = sqrt(d2);
        float ndot = dot(n, v / d) - 0.08;
        float falloff = saturate(1.0 - d / (AoWorldRadius * 1.5));
        falloff *= falloff;
        occ += saturate(ndot * 1.6) * falloff;
        weightSum += 1.0;
    }
    float ssao = weightSum > 0.0 ? occ / weightSum : 0.0;
    float combined = saturate(1.0 - ssao * 1.9 * strength);
    aoRaw[group.pixel] = combined;
}

/// Depth- and normal-aware separable bilateral blur step for half-res AO.
float bilateralAo(Image<float> src, uint2 at, uint2 halfSize, uint2 fullSize, int2 dir)
{
    uint2 fullAt = min(at * 2u, fullSize - 1u);
    float4 w0 = gWorld[fullAt];
    if (w0.w <= 0.5)
        return 1.0;
    float3 p0 = w0.xyz;
    float3 n0 = normalize(gNormal[fullAt].xyz);
    static const float Gauss[5] = { 0.25, 0.20, 0.12, 0.055, 0.015 };
    float sum = src[at] * Gauss[0];
    float total = Gauss[0];
    for (int s = 1; s <= 4; s++)
    {
        for (int sign = -1; sign <= 1; sign += 2)
        {
            int2 q = int2(at) + dir * (s * sign);
            if (q.x < 0 || q.y < 0 || q.x >= int(halfSize.x) || q.y >= int(halfSize.y))
                continue;
            uint2 fq = min(uint2(q) * 2u, fullSize - 1u);
            float4 wk = gWorld[fq];
            if (wk.w <= 0.5)
                continue;
            float3 dp = wk.xyz - p0;
            float distW = exp(-dot(dp, dp) / (26.0 * 26.0));
            float normW = pow(saturate(dot(n0, normalize(gNormal[fq].xyz))), 6.0);
            float w = Gauss[s] * distW * normW;
            sum += src[uint2(q)] * w;
            total += w;
        }
    }
    return sum / max(total, 1e-4);
}

[Pixels(over: aoTemp)]
void aoBlurX(ItemInput i, Canvas canvas)
{
    uint2 halfSize = uint2(ceil(canvas.size * 0.5));
    if (any(group.pixel >= halfSize))
        return;
    aoTemp[group.pixel] = bilateralAo(aoRaw, group.pixel, halfSize, uint2(canvas.size), int2(1, 0));
}

[Pixels(over: ao)]
void aoBlurY(ItemInput i, Canvas canvas)
{
    uint2 halfSize = uint2(ceil(canvas.size * 0.5));
    if (any(group.pixel >= halfSize))
        return;
    ao[group.pixel] = bilateralAo(aoTemp, group.pixel, halfSize, uint2(canvas.size), int2(0, 1));
}

/// How much of the sun the land lets through to `p`: a march toward it over the baked height, softened at the edge.
[Pixels(over: landShadow)]
void shadeLand(ItemInput i, Canvas canvas)
{
    uint2 halfSize = uint2(ceil(canvas.size * 0.5));
    if (any(group.pixel >= halfSize))
        return;
    uint2 at = min(group.pixel * 2u, uint2(canvas.size) - 1u);
    float4 world = gWorld[at];
    float3 way = sky.lightWay.xyz;
    if (world.w < 0.5 || -way.y < 0.005)
    {
        landShadow[group.pixel] = 1;
        return;
    }
    float3 p = world.xyz;
    float open = 1;
    float t = 24 + ign(float2(group.pixel)) * 20;
    for (uint k = 0; k < 28 && t < 9000; k++)
    {
        float3 q = p + way * t;
        float above = -q.y - bakedAt(q.xz);
        open = min(open, saturate(above / (t * 0.04) + 0.5));
        if (open <= 0)
            break;
        t *= 1.28;
    }
    if (distance(p, eyeOn(float2(1)).position) < 3500)
        open *= treeShade(p, way);
    landShadow[group.pixel] = open;
}
