module game.spike;
use engine.item;
import xanadu.art;

// A spike, in the rift's two tones: a triangle filling its grid cell (bottom corners on the cell's, point at the middle
// of its top) as a faint fill in its hue under a soft glow, traced by a near-white hairline. Drawn on a quad a little
// bigger than the cell. Sizes are item units, made screen pixels with unit.
public component SpikeCell {
    /// Half the cell's width and height (item units).
    float2 half = float2(25, 25);
    /// Its hue; the hairline is it washed towards white.
    float4 hue = float4(0.85, 0.38, 0.34, 1);
}

system spike_look
    each fragment px of entity e (in SpikeCell s, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float2 size = s.half * 2 * unit;
    let tri = Spike(size.x, size.y).measured();

    colour c = colours.transparent;
    c.paint(Radial(size * 0.75), colour(s.hue).withAlpha(0.15));
    c.paintNeon(tri, s.hue, 0.3, i.pixels(5, 2), 0.3, i.pixels(1.6, 1));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
