module game.orb;
use look;

// An orb: a bright core with a white centre in a soft glow, brighter while it is ridden, and while it waits for its
// head a ring closing onto it. The drawer sets `tint` (the orb's colour: grey once missed) and `state` from the orb
// each frame. Drawn on a quad with room for the glow and the ring. Sizes are item units, made screen pixels with `unit`.
public component Orb {
    /// The core's radius (item units).
    float radius = 22;
    float4 tint = float4(1, 0.82, 0.35, 1);
    /// How shown it is (0..1), lit while ridden (0 or 1), its approach (1 far, 0 at its head; below 0 none).
    float3 state = float3(1, 0, -1);
}
