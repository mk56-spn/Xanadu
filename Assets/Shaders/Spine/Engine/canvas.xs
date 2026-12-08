module engine.canvas;

// 2D GPU Canvas Engine on the 3-Doll Spine:
// Supports opaque rects, rounded rects with per-corner radii & border strokes, circles/rings,
// linear gradients, scissor clip rects, and set-4 bindless texture/glyph sampling.

public component CanvasPrimitive {
    float4 rect;      // x, y, w, h in screen pixels
    float4 colour;    // primary rgba
    float4 colour2;   // border / gradient end rgba
    float4 radii;     // tl, tr, br, bl corner radii (px)
    float4 clipRect;  // minX, minY, maxX, maxY (disabled if maxX <= minX)
    uint kind;        // 0=rect, 1=rounded, 2=circle, 3=gradient, 4=textured
    uint texIndex;    // bindless texture index (set 4) for kind==4
    uint depthOrder;  // sort key
    uint flags;       // bit 0 = hasBorder, bit 1 = opaque
}

public tag CanvasOpaque;

float sdRoundedBox4(float2 p, float2 b, float4 r)
{
    float2 r2 = (p.x > 0.0) ? r.yz : r.xw;
    float rad = (p.y > 0.0) ? r2.y : r2.x;
    float2 q = abs(p) - b + float2(rad, rad);
    return min(max(q.x, q.y), 0.0) + length(max(q, float2(0.0, 0.0))) - rad;
}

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
    m.setCounts(4u, 2u);
    if (_tid.x == 0u)
    {
        float2 p0 = prim.rect.xy;
        float2 sz = max(prim.rect.zw, float2(1.0, 1.0));
        float2 p1 = p0 + sz;
        float2 invScreen = 2.0 / max(screenSize, float2(1.0, 1.0));

        m.setCorner(0u, float4(p0.x * invScreen.x - 1.0, 1.0 - p0.y * invScreen.y, 0.0, 1.0), float2(0.0, 0.0), float2(0.0, 0.0), sz, float3(p0, 0.0), float3(0, 0, 1));
        m.setCorner(1u, float4(p1.x * invScreen.x - 1.0, 1.0 - p0.y * invScreen.y, 0.0, 1.0), float2(1.0, 0.0), float2(sz.x, 0.0), sz, float3(p1.x, p0.y, 0.0), float3(0, 0, 1));
        m.setCorner(2u, float4(p1.x * invScreen.x - 1.0, 1.0 - p1.y * invScreen.y, 0.0, 1.0), float2(1.0, 1.0), sz, sz, float3(p1, 0.0), float3(0, 0, 1));
        m.setCorner(3u, float4(p0.x * invScreen.x - 1.0, 1.0 - p1.y * invScreen.y, 0.0, 1.0), float2(0.0, 1.0), float2(0.0, sz.y), sz, float3(p0.x, p1.y, 0.0), float3(0, 0, 1));
        m.setTriangle(0u, 0u, 1u, 2u);
        m.setTriangle(1u, 0u, 2u, 3u);
    }
    raster m;
}

system canvas_shape
    each fragment px of entity e (in CanvasPrimitive prim)
{
    // Scissor clip rect enforcement
    if (prim.clipRect.z > prim.clipRect.x)
    {
        float2 screenPx = px.worldPos.xy;
        if (screenPx.x < prim.clipRect.x || screenPx.y < prim.clipRect.y ||
            screenPx.x > prim.clipRect.z || screenPx.y > prim.clipRect.w)
            discard;
    }

    float2 halfSize = prim.rect.zw * 0.5;
    float2 rel = px.local - halfSize;

    float d = -1.0;
    if (prim.kind == 1u)
        d = sdRoundedBox4(rel, halfSize, prim.radii);
    else if (prim.kind == 2u)
        d = length(rel) - min(halfSize.x, halfSize.y);

    float alpha = prim.kind == 0u || prim.kind == 3u || prim.kind == 4u ? 1.0 : saturate(0.5 - d);
    if (alpha <= 0.001)
        discard;

    float4 col = prim.colour;
    if (prim.kind == 3u)
        col = lerp(prim.colour, prim.colour2, px.uv.y);
    else if (prim.kind == 4u && prim.texIndex != 0u)
        col *= xanaduBindless2D[NonUniformResourceIndex(prim.texIndex)].SampleLevel(xanaduBindlessSamplers[0], px.uv, 0.0);

    if ((prim.flags & 1u) != 0u && prim.kind == 1u)
    {
        float border = saturate(1.0 - abs(d) * 0.8);
        col.rgb = lerp(col.rgb, prim.colour2.rgb, border * prim.colour2.a);
    }

    merge float4(col.rgb, col.a * alpha) into e.target with blend mix;
}
