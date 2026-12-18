module render.layers.cel_shade;
use render.layers.pose;
import xanadu.art;

/// Cel shade layer: 2 or 3 bands of directional light across the shape's uv, turning with the pose's facing.
public component CelShade {
    float angle = -0.6;
    float split = 0.45;
    float softness = 0.04;
    /// 0: two bands (shadow, lit); 1: three (and a highlight).
    uint threeBands = 0;
    float4 shadow = float4(0.55, 0.52, 0.68, 1);
    float4 highlight = float4(1.18, 1.15, 1.08, 1);
}

public float4 celShadeLayer(float4 c, ItemInput i, CelShade s, Pose p)
{
    float2 centred = i.uv * 2.0 - 1.0;
    float lit = dot(centred, fromPolar(1.0, s.angle + p.facing * 0.65)) * 0.5 + 0.5;
    float soft = max(s.softness, 0.002);
    float band = smoothstep(s.split - soft, s.split + soft, lit);
    float3 shaded = lerp(c.rgb * s.shadow.rgb, c.rgb, band);
    if (s.threeBands != 0u) {
        float hi = smoothstep(s.split + 0.25 - soft, s.split + 0.25 + soft, lit);
        shaded = lerp(shaded, c.rgb * s.highlight.rgb, hi * 0.7);
    }
    return c.withRgb(shaded);
}
