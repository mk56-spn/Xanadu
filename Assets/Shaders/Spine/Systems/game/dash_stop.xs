module game.dash_stop;
use look;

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
