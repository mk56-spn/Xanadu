module render.layers.halftone;
use render.layers.pose;
import xanadu.art;

/// Halftone layer: a comic dot screen, its dots growing down the shape and behind the plane. `spacing` is in item units.
public component Halftone {
    float spacing = 10;
    float amount = 0.45;
    float angle = 0.45;
    float4 colour = float4(0.15, 0.14, 0.24, 1);
}

public float4 halftoneLayer(float4 c, ItemInput i, Halftone h, Pose p)
{
    float2 cell = frac(rotate(i.local / max(h.spacing * i.unit, 1e-3), h.angle)) - 0.5;
    float bias = saturate(i.uv.y * 0.75 + saturate(-p.depth) * 0.35);
    float radius = bias * saturate(h.amount) * 0.55;
    float dots = 1.0 - smoothstep(radius - 0.06, radius + 0.06, length(cell));
    return c.tinted(h.colour, dots * h.colour.a);
}
