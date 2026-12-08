module game.dash_pop.frag;
use game.dash_pop;
import xanadu.art;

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
