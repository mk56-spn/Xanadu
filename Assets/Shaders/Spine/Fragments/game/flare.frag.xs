module game.flare.frag;
use game.flare;
import xanadu.art;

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
