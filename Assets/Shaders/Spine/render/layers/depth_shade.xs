module render.layers.depth_shade;
use render.layers.pose;
import xanadu.art;

/// Depth shade layer: darkens, cools and greys parts behind the plane (the pose's depth below 0), for front and back
/// limbs apart at a glance in 2.5D poses.
public component DepthShade {
    float darken = 0.45;
    float desaturate = 0.35;
    float4 tint = float4(0.45, 0.50, 0.72, 1);
}

public float4 depthShadeLayer(float4 c, ItemInput i, DepthShade d, Pose p)
{
    float back = saturate(-p.depth);
    if (back <= 0.0) return c;
    colour muted = c.saturatedBy(1.0 - saturate(d.desaturate) * back);
    return c.withRgb(muted.rgb * lerp(float3(1.0, 1.0, 1.0), d.tint.rgb, saturate(d.darken) * back));
}
