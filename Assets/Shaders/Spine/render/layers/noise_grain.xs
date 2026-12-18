module render.layers.noise_grain;
import xanadu.art;

/// Noise grain layer: a paper, cloth or stipple texture with no image. `scale` is the grain's size in item units.
public component NoiseGrain {
    float scale = 12;
    float strength = 0.14;
    float contrast = 0.5;
}

public float4 noiseGrainLayer(float4 c, ItemInput i, NoiseGrain g)
{
    float n = noise.fbm(i.local / max(g.scale * i.unit, 1e-3), 3);
    return c.withRgb(saturate(c.rgb + (n - 0.5) * 2.0 * g.contrast * g.strength));
}
