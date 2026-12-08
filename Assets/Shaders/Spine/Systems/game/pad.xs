module game.pad;
use look;

// A pad, in the rift's two tones (a soft glow and faint fills in its hue, near-white hairlines over them): a low slab
// with three chevrons pointing up. When it fires (state.x, the spring: 1 as it fires, down to 0) it flashes, the
// chevrons spring up off it and a column of light shoots up. A timed pad shows a ring closing onto it over its approach
// (state.y: 1 far, 0 at its time; below 0 none), and in the editor a ring marking it as timed (state.z: the ring's
// alpha; 0 none). The drawer sets `state` from the pad each frame. Drawn on a quad with room above for the column and
// round it for the rings. Sizes are item units, made screen pixels with `unit`.
public component Pad {
    /// The slab's half width and half height (item units).
    float2 half = float2(75, 14);
    /// Its hue; the hairlines are it washed towards white.
    float4 tint = float4(0.82, 0.5, 0.68, 1);
    /// The spring, the approach and the editor's ring, as above.
    float3 state = float3(0, -1, 0);
}
