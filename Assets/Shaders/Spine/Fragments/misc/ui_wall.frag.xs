module misc.ui_wall.frag;
use misc.ui_wall;

// Doll 3: the wall's quads, opaque and depth tested. A row is a rounded rect, cut at its corners (what is behind shows
// through the cut) and a little darker towards its foot, with a light rim; the floor is a grid fading into the distance.
[Opaque]
system wall3d_look
    each fragment px of entity e (in WallScene s, in DynamicMesh mesh)
{
    WallQuad q = mesh.at<WallQuad>(px.primId);
    float4 colour;
    if (q.kind == 1u) {
        float2 cell = abs(frac(px.worldPos.xz / 400.0 + 0.5) - 0.5) * 400.0;
        float lineW = max(fwidth(px.worldPos.x), fwidth(px.worldPos.z)) * 1.5 + 1.0;
        float line = 1.0 - saturate(min(cell.x, cell.y) / lineW);
        float far = saturate(length(px.worldPos.xz - s.eye.xz) / 60000.0);
        colour = float4(lerp(q.colour.rgb + line * float3(0.10, 0.12, 0.16), float3(0.02, 0.02, 0.03), far), 1.0);
    } else {
        float2 inner = px.rectSize * 0.5 - float2(q.radius, q.radius);
        float2 d2 = abs(px.local) - inner;
        float d = length(max(d2, float2(0.0, 0.0))) + min(max(d2.x, d2.y), 0.0) - q.radius;
        if (d > 0.0) discard;
        float rim = 1.0 - saturate(-d / max(fwidth(d) * 1.5, 1e-4));
        colour = float4(q.colour.rgb * (1.0 - 0.15 * px.uv.y) + rim * 0.18, 1.0);
    }
    merge colour into e.target;
}

// The wall's surface on the stage.
system wall3d_show
    each fragment px of entity e (in WallScreen w)
{
    merge sampleSurface(w.surface, px.screenUv) into e.target;
}
