module game.dash_stop;
use engine.item;
import xanadu.art;

// A dash ender, in the rift's two tones: a soft glow in its hue, the block as a faint fill with a wide faint edge, and a
// near-white hairline round it and across its middle each way (a stop sign for dashes: a dash ends on the centre,
// whichever way it came). Drawn on a quad a little bigger than the block so the glow has room. Sizes are item units,
// made screen pixels with unit.
public component DashStop {
    /// The block's half width and half height (item units).
    float2 half = float2(55, 55);
    /// The border's width, the bars' thickness, and how far the glow reaches past the block (item units).
    float3 lines = float3(3, 4, 30);
    /// Its hue; the hairlines are it washed towards white.
    float4 tint = float4(0.85, 0.62, 0.42, 1);
}

system dash_stop_look
    each fragment px of entity e (in DashStop s, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float2 size = s.half * 2 * unit;
    let block = Box(size).measured();
    let bars = Line(float2(-size.x * 0.28, 0), float2(size.x * 0.28, 0)).or(Line(float2(0, -size.y * 0.28), float2(0, size.y * 0.28)));

    colour c = colours.transparent;
    c.paint(Radial(size * 0.5 + s.lines.z * unit), s.tint.withAlpha(0.18));
    c.paintNeon(block, s.tint, 0.14, i.pixels(5, 2), 0.35, i.pixels(2, 1));
    c.paint(bars.stroked(i.pixels(5, 2)), s.tint.withAlpha(0.35));
    c.paint(bars.stroked(i.pixels(2, 1)), s.tint.washed(0.85).withAlpha(0.85));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
