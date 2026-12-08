module ui2d_draw.frag;
use ui2d_draw;

// A node's fill: a rounded rect over its DrawRect, antialiased over a pixel.
system ui2d_fill_look
    each fragment px of entity e (in UiFill f)
{
    float2 inner = px.rectSize * 0.5 - float2(f.radius, f.radius);
    float2 q = abs(px.local) - inner;
    float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - f.radius;
    merge float4(f.colour.rgb, f.colour.a * saturate(0.5 - d)) into e.target with blend mix;
}
