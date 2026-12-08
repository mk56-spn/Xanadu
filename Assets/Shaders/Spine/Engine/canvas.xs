module engine.canvas;

public component CanvasPrimitive {
    float4 rect;
    float4 colour;
    float4 radii;
    uint kind;
    uint depthOrder;
    uint clipId;
    uint flags;
}

public tag CanvasOpaque;

system canvas_layout_fast
    groups 1 of 512
{
    groupshared float4 scratch[512];
    scratch[_gid.x] = float4(0.0, 0.0, 0.0, 0.0);
    GroupMemoryBarrierWithGroupSync();
}

system canvas_quad_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in CanvasPrimitive prim)
{
    raster m;
}

[Opaque]
system canvas_opaque_rect
    each fragment px of entity e (in CanvasPrimitive prim)
{
    merge prim.colour into e.target;
}

system canvas_rounded_shape
    each fragment px of entity e (in CanvasPrimitive prim)
{
    float2 halfSize = prim.rect.zw * 0.5;
    float r = prim.radii.x;
    float2 p = abs(px.local - halfSize) - (halfSize - float2(r, r));
    float d = length(max(p, float2(0.0, 0.0))) + min(max(p.x, p.y), 0.0) - r;
    float alpha = saturate(0.5 - d);
    merge float4(prim.colour.rgb, prim.colour.a * alpha) into e.target with blend mix;
}
