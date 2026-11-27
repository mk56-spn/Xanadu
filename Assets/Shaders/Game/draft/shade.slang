// An updraft, in the rift's two tones (faint fills in its hue, near-white
// hairlines over them): a column of air fading up from its emitter past the hover, wisps
// rising through it on the song's clock, a short bar where it holds the body
// (bobbing on the beat), and the emitter itself, a slab with vents. The drawer
// sets draft_state from the draft each frame (the song's seconds, where the
// hover is, how bright its bar is). The quad runs from the top of the column
// down to the slab's foot; the draft's place (the vent) is the middle of the
// slab. Sizes are item units, made screen pixels with `unit`.
import xanadu;

// Half the emitter's width, how far the column reaches above the vent, the slab's height (item units).
[Default(180, 750, 24, 0)] uniform float4 draft_box;
// Its hue; the hairlines are it washed towards white.
[Default(0.55, 0.88, 1, 1)] uniform colour draft_tint;
// The song's seconds, the hover's height from the vent (item units, up is negative), the hover bar's alpha.
[Default(0, -600, 0.35, 0)] uniform float4 draft_state;

static const int Wisps = 7;

colour washed(float k) { return colour(lerp(draft_tint.rgb, float3(1), k)); }

float4 shade(ItemInput i)
{
    float halfWidth = draft_box.x * unit, reach = draft_box.y * unit, slabHeight = draft_box.z * unit;
    // The vent, from the quad's middle: half way between the column's top and the slab's foot.
    float2 vent = float2(0, (reach - slabHeight * 0.5) * 0.5);

    colour c = colours.transparent;

    // The column: air fading out on its way up, past the hover.
    float2 column = vent - float2(0, reach * 0.5);
    float foot = Linear(reach).rotated(PI / 2).moved(column).amount();
    c.paint(Box(float2(halfWidth * 2, reach)).moved(column).filled(), washed(0).withAlpha(0.12 * foot));

    // Wisps rising through it, each on its own lane and phase, by song time.
    for (int k = 0; k < Wisps; k++)
    {
        float risen = saw(draft_state.x / 0.9 + k * 0.618);
        float2 start = vent + float2(halfWidth * (2 * saw(k * 0.37 + 0.1) - 1), -reach * risen);
        float length = (30 + 40 * (1 - risen)) * unit;
        c.paint(Line(start, start - float2(0, length), i.pixels(2, 1)), washed(0.6).withAlpha(0.5 * (1 - risen)));
    }

    // The hover: a short bar where the body is held.
    float2 hover = vent + float2(0, draft_state.y * unit);
    c.paint(Line(hover - float2(halfWidth * 0.5, 0), hover + float2(halfWidth * 0.5, 0), i.pixels(5, 2)), washed(0).withAlpha(draft_state.z));
    c.paint(Line(hover - float2(halfWidth * 0.5, 0), hover + float2(halfWidth * 0.5, 0), i.pixels(2, 1)), washed(0.85).withAlpha(draft_state.z * 2));

    // The emitter: a slab, a faint fill and wide faint edge under a hairline, with five vents across it.
    float edge = i.pixels(2, 1);
    let slab = Box(float2(halfWidth * 2, slabHeight)).moved(vent);
    c.paint(slab.measured(), washed(0).withAlpha(0.18));
    c.paint(slab.stroked(i.pixels(5, 2)), washed(0).withAlpha(0.35));
    c.paint(slab.stroked(edge), washed(0.85).withAlpha(0.85));
    float ventHalf = slabHeight * 0.5 - 3;
    c.paint(Line(float2(0, -ventHalf), float2(0, ventHalf), edge).tiled(float2(halfWidth / 3, 1e5), float2(2, 0)).moved(vent),
        washed(0.85).withAlpha(0.6));

    // The item's colour carries its self modulate and fades.
    return c * i.colour;
}
