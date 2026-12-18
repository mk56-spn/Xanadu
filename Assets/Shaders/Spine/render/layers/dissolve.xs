module render.layers.dissolve;
import xanadu.art;

/// Dissolve layer: eats the colour away in noisy patches as `amount` goes 0 to 1, a glowing rim where it burns.
/// `scale` is the patch size in item units; the edge colour's alpha is the rim's width (0..1 of the amount).
public component Dissolve {
    float amount = 0.35;
    float scale = 40;
    float4 edge = float4(1, 0.55, 0.15, 0.08);
}

public float4 dissolveLayer(float4 c, ItemInput i, Dissolve d)
{
    float n = noise.fbm(i.local / max(d.scale * i.unit, 1e-3), 4);
    float left = n - d.amount * (1.0 + d.edge.a);
    if (left < 0.0) return c.withAlpha(0.0);
    float rim = 1.0 - smoothstep(0.0, max(d.edge.a, 1e-3), left);
    return c.tinted(d.edge, d.amount > 0.0 ? rim : 0.0);
}
