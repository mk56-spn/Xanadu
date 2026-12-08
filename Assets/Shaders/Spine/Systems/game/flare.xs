module game.flare;
use look;

// A lens flare worked out per pixel round the middle of the shape it is drawn on. Sizes are in item units (design
// pixels), turned into screen pixels with unit like the rest of the library, so it scales with the item and the view,
// never with the shape's outline. A fitted item has the CPU size `box.xy` to its shape; otherwise the box is its own
// and the shape only clips it. It holds still: anything that moves it over time does so from outside.
public component Flare {
    /// Half width, half height of the box the streaks reach across (item units), axes (1 or 2), streak thickness (item
    /// units).
    float4 box = float4(160, 160, 1, 8);
    /// Core radius, halo radius (item units), halo brightness, intensity.
    float4 light = float4(24, 144, 0.35, 1);
    /// The flare's colour.
    float4 tint = float4(1, 0.6, 0.25, 1);
    /// Streak falloff, heat.
    float2 shape = float2(1.5, 0.7);
}
