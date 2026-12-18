module render.layers.outline;
import xanadu.art;

/// Outline layer: a crisp stroke just inside the shape's uv edge. `width` is a share of the uv (0..0.5).
public component EdgeStroke {
    float width = 0.06;
    float softness = 0.015;
    float4 colour = float4(0.08, 0.07, 0.12, 1);
}

public float4 outlineLayer(float4 c, ItemInput i, EdgeStroke o)
{
    float2 d = min(i.uv, 1.0 - i.uv);
    float soft = max(o.softness, 0.002);
    float stroke = 1.0 - smoothstep(o.width - soft, o.width + soft, min(d.x, d.y));
    return c.tinted(o.colour, stroke * o.colour.a);
}
