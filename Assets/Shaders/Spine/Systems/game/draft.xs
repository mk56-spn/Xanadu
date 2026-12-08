module game.draft;
use look;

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
