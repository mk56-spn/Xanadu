module game.draft.frag;
use game.draft;
import xanadu.art;

system draft_look
    each fragment px of entity e (in Draft d, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    float halfWidth = d.box.x * unit, reach = d.box.y * unit, slabHeight = d.box.z * unit;
    // The vent, from the quad's middle: half way between the column's top and the slab's foot.
    float2 vent = float2(0, (reach - slabHeight * 0.5) * 0.5);

    colour c = colours.transparent;

    // The column: air fading out on its way up, past the hover.
    float2 column = vent - float2(0, reach * 0.5);
    float foot = Linear.vertical(reach).moved(column).amount();
    c.paint(Box(float2(halfWidth * 2, reach)).moved(column).filled(), d.tint.withAlpha(0.12 * foot));

    // Wisps rising through it, each on its own lane and phase, by song time.
    for (int k = 0; k < DraftWisps; k++)
    {
        float risen = saw(d.state.x / 0.9 + k * 0.618);
        float2 start = vent + float2(halfWidth * (2 * saw(k * 0.37 + 0.1) - 1), -reach * risen);
        float length = (30 + 40 * (1 - risen)) * unit;
        c.paint(Line(start, start - float2(0, length), i.pixels(2, 1)), d.tint.washed(0.6).withAlpha(0.5 * (1 - risen)));
    }

    // The hover: a short bar where the body is held.
    float2 hover = vent + float2(0, d.state.y * unit);
    c.paint(Line(hover - float2(halfWidth * 0.5, 0), hover + float2(halfWidth * 0.5, 0), i.pixels(5, 2)), d.tint.withAlpha(d.state.z));
    c.paint(Line(hover - float2(halfWidth * 0.5, 0), hover + float2(halfWidth * 0.5, 0), i.pixels(2, 1)), d.tint.washed(0.85).withAlpha(d.state.z * 2));

    // The emitter: a slab, a faint fill and wide faint edge under a hairline, with five vents across it.
    float edge = i.pixels(2, 1);
    let slab = Box(float2(halfWidth * 2, slabHeight)).moved(vent).measured();
    c.paintNeon(slab, d.tint, 0.18, i.pixels(5, 2), 0.35, edge);
    float ventHalf = slabHeight * 0.5 - 3;
    c.paint(Line(float2(0, -ventHalf), float2(0, ventHalf), edge).tiled(float2(halfWidth / 3, 1e5), float2(2, 0)).moved(vent),
        d.tint.washed(0.85).withAlpha(0.6));

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
