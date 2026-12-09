module game.flare;
use engine.item;
import xanadu.art;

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

system flare_look
    each fragment px of entity e (in Flare f, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    // This pixel from the shape's middle, in item units.
    float2 p = i.canvas.centred / unit;
    float2 halfSize = max(f.box.xy, float2(1e-4));
    float d = length(p);

    float thickness = max(f.box.w, 1e-4);
    float falloff = f.shape.x;
    float lines = flare.streak(p, halfSize.x, thickness, 0.0, falloff);
    if (f.box.z > 1.5)
        lines += flare.streak(p.yx, halfSize.y, thickness, 0.0, falloff);

    float core = flare.core(p, f.light.x * 0.70710678);
    float halo = pow(saturate(1.0 - d / max(f.light.y, 1e-3)), 2.0) * f.light.z;

    // Nothing reaches the shape's edge, so its outline never shows.
    float edge = flare.edgeFade(i.canvas);
    float energy = (core + lines + halo) * f.light.w * edge;

    // The core and the streaks' brightest parts run hot, towards white (kept in sRGB).
    float hot = saturate(core + lines * 0.35) * f.shape.y;
    float3 tint = colour(f.tint).washed(hot).rgb;

    // The item's colour carries self modulate and group fades.
    merge float4(tint * i.colour.rgb, saturate(energy) * f.tint.a * i.colour.a) into e.target with blend mix;
}
