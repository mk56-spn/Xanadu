module game.hit_bar.frag;
use game.hit_bar;
import xanadu.art;

system hit_bar_look
    each fragment px of entity e (in HitBar h, in Unit u)
{
    ItemInput i = itemInput(px, float4(1.0), u.pixels);
    if (h.since < 0.0 || h.since >= HitBarLife)
        discard;

    float progress = saturate(h.since / HitBarLife);
    float narrowing = ease.outQuad(progress);
    float fade = 1 - progress;
    fade *= fade;
    float half = i.canvas.size.x / 2 * (1 - 0.7 * narrowing);
    float core = max(1.0, half * 0.18);

    colour c = colours.transparent;
    // The glow: full down the middle, nothing at its sides.
    c.paint(Box(float2(half, i.canvas.size.y)).filled(half), colour(h.colour).withAlpha(h.colour.a * 0.55 * fade));
    c.paint(Box(float2(core, i.canvas.size.y)), colours.white.withAlpha(0.8 * fade));
    merge c into e.target with blend mix;
}
