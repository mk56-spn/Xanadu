module game.note_pop;
use look;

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
