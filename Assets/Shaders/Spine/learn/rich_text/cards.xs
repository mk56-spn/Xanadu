module learn.rich_text.cards;

// The look behind the text: a dark backdrop and one rounded card behind each panel. Nothing here is about rich
// text; it is the plainest fragment shader on the Spine. An entity wears a tag, `DrawRect` gives it a box, and
// a `system ... each fragment` paints every pixel of that box.
public tag TourBackdrop;
public tag TourCard;

system rich_tour_backdrop
    each fragment px of entity e with TourBackdrop
{
    float2 p = px.uv * 2.0 - 1.0;
    float3 c = lerp(float3(0.07, 0.05, 0.14), float3(0.02, 0.02, 0.05), saturate(length(p * float2(0.8, 1.0))));
    merge float4(c, 1.0) into e.target with blend mix;
}

/// A rounded card with a faint top light and a thin rim.
system rich_tour_card
    each fragment px of entity e with TourCard
{
    float2 half = px.rectSize * 0.5;
    float2 q = abs(px.local) - (half - 16.0);
    float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - 16.0;
    float fill = saturate(0.5 - d);
    float rim = saturate(1.0 - abs(d + 1.0));
    float3 c = lerp(float3(0.13, 0.11, 0.22), float3(0.08, 0.07, 0.14), px.uv.y);
    float4 col = float4(c, 0.9 * fill);
    col.rgb = lerp(col.rgb, float3(0.55, 0.45, 0.95), rim * 0.6);
    col.a = max(col.a, rim * 0.5);
    merge col into e.target with blend mix;
}
