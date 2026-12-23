module engine.shapes2d;

// Small 2D drawing helpers shared across games, UI and effects.

/// Hash-based pseudo-random number in [0, 1) from a 2D seed.
public float random(float2 seed) { return frac(sin(dot(seed, float2(12.9898, 78.233))) * 43758.5453); }

/// Hash-based pseudo-random number in [0, 1) from a 1D seed.
public float random(float seed) { return frac(sin(seed * 12.9898) * 43758.5453); }

/// Euclidean distance from point `p` to the line segment `a`..`b`.
public float distanceToSegment(float2 p, float2 a, float2 b)
{
    float2 ab = b - a;
    float d2 = dot(ab, ab);
    float t = d2 > 1e-8 ? saturate(dot(p - a, ab) / d2) : 0;
    return length(p - (a + ab * t));
}

/// Scale factor from 1920x1080 design pixels to the current screen width.
public float designScale() { return screenSize.x / 1920.0; }

/// Straight-alpha Porter-Duff `over` compositing of `over` on top of `under`.
public float4 blendOver(float4 over, float4 under)
{
    float a = over.a + under.a * (1 - over.a);
    float3 rgb = a > 1e-6 ? (over.rgb * over.a + under.rgb * under.a * (1 - over.a)) / a : float3(0);
    return float4(rgb, a);
}

/// Antialiased filled circle coverage (0..1) for distance `d` from center, radius `r`, and pixel edge softness `aa`.
public float disc(float d, float r, float aa = 1.0) { return saturate((r - d) / max(aa, 1e-4) + 0.5); }

/// Antialiased ring coverage (0..1) centered at radius `r` with half-thickness `halfWidth` and pixel edge softness `aa`.
public float ring(float d, float r, float halfWidth, float aa = 1.0) { return saturate((halfWidth - abs(d - r)) / max(aa, 1e-4) + 0.5); }

/// Cubic ease-out in [0, 1].
public float easeOutCubic(float t) { float u = 1.0 - saturate(t); return 1.0 - u * u * u; }

/// Premultiplied additive light layer: RGB scaled by `alpha`, with alpha 0 so it adds without darkening underlayers.
public float4 premulLight(float3 colour, float alpha) { return float4(colour * alpha, 0); }

/// Fast integer hash to [0, 1) for particle seeds.
public float hash1(uint x)
{
    x ^= x >> 16;
    x *= 0x7FEB352Du;
    x ^= x >> 15;
    x *= 0x846CA68Bu;
    x ^= x >> 16;
    return float(x & 0x00FFFFFFu) / 16777216.0;
}
