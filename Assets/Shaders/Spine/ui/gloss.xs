module ui.gloss;

// Glass, gel, sky and grass, after the interfaces of the 2000s ("Frutiger Aero"). ui/aero dresses widgets with them, and
// ar_infinity/aero hit objects.

public const float3 White = float3(1, 1, 1);
public const float3 Navy = float3(0.02, 0.17, 0.34);
public const float3 Aqua = float3(0.05, 0.56, 0.93);
public const float3 Leaf = float3(0.33, 0.76, 0.10);
public const float3 Silver = float3(0.56, 0.67, 0.76);

/// Shiny plastic, `v` from its top (0) to its bottom (1): a pale gloss with a hard lower edge, and light gathered at the bottom.
public float3 gel(float3 base, float v)
{
    float3 body = lerp(base * 0.78, min(base * 1.25 + 0.10, White), smoothstep(0.35, 1, v));
    float3 gloss = lerp(min(base * 1.15 + 0.06, White), White, lerp(0.70, 0.24, saturate(v * 2)));
    return lerp(gloss, body, smoothstep(0.46, 0.52, v));
}

/// A glass ball's colour at `n`, which is 1 long at its edge. `shine` is how white the gloss on its upper half is.
public float3 glass(float2 n, float3 base, float shine)
{
    float3 c = lerp(base * 0.72, min(base * 1.3 + 0.12, White), smoothstep(-0.3, 1.0, n.y));
    c *= lerp(1, 0.72, smoothstep(0.78, 1, length(n)));
    float gloss = saturate(1.2 - length((n - float2(0, -0.44)) / float2(0.74, 0.46))) * 4;
    return lerp(c, White, saturate(gloss) * shine * lerp(0.9, 0.25, saturate(n.y + 0.9)));
}

public float hash(float n) { return frac(sin(n * 127.1) * 43758.5453); }

/// A soap bubble of radius `r` over a colour: a bright rim and a glint.
public float3 bubbleOver(float3 c, float2 d, float r)
{
    float far = length(d);
    if (far > r + 1) return c;
    float rim = smoothstep(0.55, 1, far / r), shine = smoothstep(0.30, 0.12, length(d / r - float2(-0.38, -0.42)));
    return lerp(c, White, saturate(0.08 + 0.6 * rim * rim + 0.9 * shine) * saturate(r + 0.5 - far));
}

public const float GrassHeight = 64;

/// Sky, sun and ribbons of light, `p` from the top left of an area. The ribbons move with `clock`.
public float3 sky(float2 p, float2 size, float clock)
{
    float t = saturate(p.y / max(size.y - GrassHeight, 1));
    float3 c = lerp(float3(0.02, 0.36, 0.78), float3(0.10, 0.68, 0.94), smoothstep(0, 0.55, t));
    c = lerp(c, float3(0.74, 0.96, 0.98), smoothstep(0.5, 1, t));
    c = lerp(c, float3(1, 0.98, 0.80), exp(-length(p - float2(0.8 * size.x, size.y - GrassHeight - 14)) / 34));
    for (uint i = 0; i < 3; i++) {
        float along = p.x / size.x, middle = size.y * (0.22 + 0.27 * i) + 70 * sin(along * 3.2 + i * 1.9 + clock * 0.12) - 90 * along;
        float d = p.y - middle;
        c = lerp(c, White, (d > 0 ? exp(-d / 46) : saturate(1 + d / 1.5)) * 0.24);
    }
    return c;
}

/// Two hills of grass over a colour, along the bottom of an area.
public float3 grassOver(float3 c, float2 p, float2 size)
{
    float up = size.y - p.y, back = GrassHeight - 12 + 15 * sin(p.x * 0.014 + 0.6), front = GrassHeight - 34 + 13 * sin(p.x * 0.017 + 3.6);
    c = lerp(c, lerp(float3(0.20, 0.62, 0.10), float3(0.72, 0.92, 0.28), saturate(up / back)), saturate(back - up + 0.5));
    return lerp(c, lerp(float3(0.08, 0.46, 0.08), float3(0.52, 0.84, 0.16), saturate(up / front)), saturate(front - up + 0.5));
}
