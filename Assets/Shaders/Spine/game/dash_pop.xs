module game.dash_pop;
use engine.item;
import xanadu.art;

// A hit dash's pop, in screen pixels round its middle: its bar flashing white, stretching out and thinning, with two
// sparks racing out along it. The drawer sizes the quad to hold them and sets the numbers each frame.
public component DashPop {
    /// The bar's width and height, how far out the sparks are, their radius (pixels).
    float4 shape = float4(150, 10, 80, 10);
    /// How faded it is (1 fresh, 0 gone).
    float fade = 1;
}

system dash_pop_look
    each fragment px of entity e (in DashPop d, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float fade = saturate(d.fade);

    colour c = colours.transparent;
    c.paint(Box(d.shape.xy), colours.white.withAlpha(0.85 * fade * fade));
    // One spark out to the right, mirrored to the left.
    c.paint(Circle(d.shape.w).moved(float2(d.shape.z, 0)).mirrored(), colours.white.withAlpha(fade));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
