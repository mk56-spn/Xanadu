module ui.frosted_glass.frag;
use ui.frosted_glass;

system frosted_glass_look
    each fragment px of entity e (in FrostedGlass g, in Modulate m)
    reads backdrop
{
    float3 behind = backdrop.sampleLod(px.screenUv, g.blurLod).rgb;
    merge float4(lerp(behind, m.colour.rgb, m.colour.a), 1.0) into e.target with blend mix;
}
