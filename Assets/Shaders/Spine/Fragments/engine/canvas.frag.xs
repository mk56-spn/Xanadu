module engine.canvas.frag;
use engine.canvas;

// Doll 3 Fragment: shades 2D CanvasPrimitive entities (rects, rounded boxes with borders, circles, gradients, bindless textures, scissor clips).
system canvas_shape
    each fragment px of entity e (in CanvasPrimitive prim)
{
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
