module game.saw;
use look;

// A saw, in the rift's two tones: a soft glow in its hue, the toothed blade as a faint wide fill, and a near-white
// hairline tracing the teeth, a ring inside them and the hub. It spins on the game's clock. Drawn on a quad a little
// bigger than the teeth so the glow has room. Sizes are item units, made screen pixels with unit.
public component Saw {
    /// The teeth's outer radius (item units).
    float radius = 80;
    /// Its hue; the hairlines are it washed towards white.
    float4 hue = float4(0.85, 0.38, 0.34, 1);
}
