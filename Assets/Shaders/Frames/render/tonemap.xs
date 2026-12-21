module render.tonemap;

// Light to what the screen shows: the ACES filmic curve (Narkowicz's fit), then sRGB.

public float3 tonemapped(float3 light)
{
    float3 c = saturate((light * (2.51 * light + 0.03)) / (light * (2.43 * light + 0.59) + 0.14));
    return select(c <= 0.0031308, c * 12.92, 1.055 * pow(max(c, 0.0), 1.0 / 2.4) - 0.055);
}
