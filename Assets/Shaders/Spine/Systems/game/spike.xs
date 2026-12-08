module game.spike;
use look;

// A spike, in the rift's two tones: a triangle filling its grid cell (bottom corners on the cell's, point at the middle
// of its top) as a faint fill in its hue under a soft glow, traced by a near-white hairline. Drawn on a quad a little
// bigger than the cell. Sizes are item units, made screen pixels with unit.
public component SpikeCell {
    /// Half the cell's width and height (item units).
    float2 half = float2(25, 25);
    /// Its hue; the hairline is it washed towards white.
    float4 hue = float4(0.85, 0.38, 0.34, 1);
}
