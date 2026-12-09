module game.note_pop;
use engine.item;
import xanadu.art;

// A hit note's pop, in screen pixels round its middle: the note's body (a ring in its colour round a dark core, from
// the note designs, drawn at a 36-unit radius and scaled), swelling and fading, a shockwave racing out from its edge
// and thinning, and a white flash over it at the start. The drawer sizes the quad to hold the shockwave and sets the
// numbers each frame.
public component NotePop {
    float4 tint = float4(1, 1, 1, 1);
    /// The body's radius, the shockwave's radius and width, the flash's alpha (pixels).
    float4 shape = float4(36, 50, 4, 0);
    /// The flash's radius.
    float flash = 36;
}

static const colour NotePopRim = colour(0.973, 0.98, 0.988);
static const colour NotePopCore = colour(0.118, 0.161, 0.231);

system note_pop_look
    each fragment px of entity e (in NotePop p, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float radius = p.shape.x;
    // The designs are drawn at a 36-unit radius; everything in the body scales with it.
    float k = radius / 36;
    float a = p.tint.a;

    let body = Circle(radius).measured();
    let core = Circle(20 * k).measured();

    colour c = colours.transparent;
    c.paint(body, p.tint);
    c.paint(body.stroked(4 * k), NotePopRim.withAlpha(a));
    c.paint(core, NotePopCore.withAlpha(a));
    c.paint(core.stroked(5 * k), NotePopRim.withAlpha(a));

    // The shockwave.
    c.paint(Circle(p.shape.y).stroked(p.shape.z), colour(p.tint).withAlpha(a * 0.8));

    // The flash.
    if (p.shape.w > 0)
        c.paint(Circle(p.flash), colours.white.withAlpha(p.shape.w));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
