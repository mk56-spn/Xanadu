module frosted_glass;

public component FrostedGlass {
    float blurLod;
    float4 tint;
    float cornerRadius;
}

system frosted_glass_look
    each fragment px of entity e (in FrostedGlass g)
    reads backdrop
{
    float3 behind = backdrop.sampleLod(px.screenUv, g.blurLod).rgb;
    float4 col = float4(lerp(behind, g.tint.rgb, g.tint.a), 1.0);
    merge col into e.target with blend mix;
}
