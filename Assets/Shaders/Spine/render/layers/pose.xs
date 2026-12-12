module render.layers.pose;

// Layers: pure functions that change the colour an item already has (its texture, the look under it, its text),
// called in order by the item's own look on its own colour (Docs/xslang/spine.md §9.3 item 1). No extra draws, no
// screen copy. Each layer is a module here: a component holding its settings and one function,
// `float4 nameLayer(float4 colour, ItemInput i, Settings s, …)`.
//
// A rig's pose, which several layers follow: which way the part faces (radians, 0 ahead), how far behind the plane
// it sits (below 0 behind), and how fast it moves (pixels a second). The animator sets it per part; 0 is a part at rest.
public component Pose {
    float facing = 0;
    float depth = 0;
    float2 speed = float2(0, 0);
}
