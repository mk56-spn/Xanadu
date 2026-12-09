module game.hit_bar;
use engine.item;
import xanadu.art;

// A bar of light up and down the field through a note just hit, so the hit lands with some weight: the note's colour,
// soft at its sides, a white core at first. It narrows and fades fast: a beat struck, not a light left on. The game
// draws one quad per hit, a column centred on the note as wide as the bar starts, and hands it the note's hit from the
// chart: how long ago it was hit and its colour.
public component HitBar {
    /// Seconds since the note was hit; below 0 while it hasn't been.
    float since = -1;
    /// The note's colour.
    float4 colour = float4(1, 1, 1, 1);
}

/// How long a bar lasts (seconds).
public const float HitBarLife = 0.26;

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
