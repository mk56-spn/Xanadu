module render.tonemap.aces;

// The ACES filmic curve, Narkowicz's fit.

float3 tonemapAces(float3 c)
{
    return saturate((c * (2.51 * c + 0.03)) / (c * (2.43 * c + 0.59) + 0.14));
}
