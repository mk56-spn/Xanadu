module game.draft;
use engine.item;
import xanadu.art;

// An updraft, in the rift's two tones (faint fills in its hue, near-white hairlines over them): a column of air fading
// up from its emitter past the hover, wisps rising through it on the song's clock, a short bar where it holds the body
// (bobbing on the beat), and the emitter itself, a slab with vents. The drawer sets `state` from the draft each frame
// (the song's seconds, where the hover is, how bright its bar is). The quad runs from the top of the column down to
// the slab's foot; the draft's place (the vent) is the middle of the slab. Sizes are item units, made screen pixels
// with `unit`.
public component Draft {
    /// Half the emitter's width, how far the column reaches above the vent, the slab's height (item units).
    float3 box = float3(180, 750, 24);
    /// Its hue; the hairlines are it washed towards white.
    float4 tint = float4(0.55, 0.88, 1, 1);
    /// The song's seconds, the hover's height from the vent (item units, up is negative), the hover bar's alpha.
    float3 state = float3(0, -600, 0.35);
}

public const int DraftWisps = 7;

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
