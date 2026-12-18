module render.layers.rim_light;
use render.layers.pose;
import xanadu.art;

/// Rim light layer: an edge highlight on one side of the shape, turning with the pose's facing.
public component RimLight {
    float angle = -0.5;
    float width = 0.16;
    float strength = 0.85;
    float4 colour = float4(1, 0.96, 0.85, 1);
}

public float4 rimLightLayer(float4 c, ItemInput i, RimLight r, Pose p)
{
    float2 centred = i.uv * 2.0 - 1.0;
    float band = smoothstep(1.0 - max(r.width, 0.01), 1.0, saturate(length(centred)));
    float side = smoothstep(0.0, 0.65, dot(normalize(centred + float2(1e-5, 0.0)), fromPolar(1.0, r.angle + p.facing * 0.65)));
    return c.tinted(r.colour, band * side * saturate(r.strength));
}
