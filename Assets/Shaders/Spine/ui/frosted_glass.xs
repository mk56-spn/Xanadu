module ui.frosted_glass;
use engine.item;

// Blurs whatever is drawn behind a translucent panel, so text on it stays readable: the backdrop read at a blurrier
// mip, with the panel's own colour (Modulate) laid over it by its alpha.
public component FrostedGlass {
    /// The backdrop's mip: each step halves its resolution, so higher blurs more.
    float blurLod = 3;
}

system frosted_glass_look
    each fragment px of entity e (in FrostedGlass g, in Modulate m)
    reads backdrop
{
    float3 behind = backdrop.sampleLod(px.screenUv, g.blurLod).rgb;
    merge float4(lerp(behind, m.colour.rgb, m.colour.a), 1.0) into e.target with blend mix;
}
