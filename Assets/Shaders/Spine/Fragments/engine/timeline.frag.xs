module engine.timeline.frag;
use engine.timeline;

// Doll 3 Fragment: shades timeline marks (lines, playheads, diamond/circle keys, gradients).
system timeline_mark_frag
    each fragment px of entity e (in TimelineMark mk)
{
    uint kind = mk.look.x;
    float2 centered = px.uv * 2.0 - 1.0;
    float alpha = 1.0;
    if (kind == 3u) // KEY_DIAMOND
        alpha = saturate((1.0 - (abs(centered.x) + abs(centered.y))) * 6.0);
    else if (kind == 4u) // KEY_CIRCLE
        alpha = saturate((1.0 - length(centered)) * 6.0);

    float4 col = kind == 9u ? lerp(mk.colour, mk.other, px.uv.y) : mk.colour;
    merge float4(col.rgb, col.a * alpha) into e.target with blend mix;
}
