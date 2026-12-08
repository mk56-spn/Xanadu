module game.block;
use look;

// A block, in the rift's two tones: one grid cell of solid as a faint fill in its hue with a wide faint edge, and a
// near-white hairline round it. A soft glow sits just round it. Drawn on a quad a little bigger than the cell. Sizes
// are item units, made screen pixels with unit. Its look: Fragments/game/block.frag.xs.
public component Block {
    /// Half the cell's width and height (item units).
    float2 half = float2(25, 25);
    /// Its hue; the hairline is it washed towards white.
    float4 hue = float4(0.52, 0.6, 0.74, 1);
}
