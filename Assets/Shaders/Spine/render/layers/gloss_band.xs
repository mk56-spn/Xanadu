module render.layers.gloss_band;
use render.layers.pose;
import xanadu.art;

/// Gloss band layer: an angled sheen across visors, metal plates and blades, sliding with the pose's facing.
public component GlossBand {
    float angle = 0.55;
    float offset = 0.35;
    float width = 0.14;
    float strength = 0.75;
    float4 colour = float4(1, 1, 1, 1);
}

public float4 glossBandLayer(float4 c, ItemInput i, GlossBand g, Pose p)
{
    float along = dot(i.uv - 0.5, fromPolar(1.0, g.angle)) + p.facing * 0.18;
    float w = max(g.width, 0.01);
    float primary = 1.0 - smoothstep(w * 0.5, w, abs(along - (g.offset - 0.5)));
    float secondary = 1.0 - smoothstep(w * 0.2, w * 0.45, abs(along - (g.offset - 0.5 + w * 1.45)));
    return c.tinted(g.colour, saturate(primary + secondary * 0.55) * saturate(g.strength));
}
