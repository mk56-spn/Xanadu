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
    float2 halfSize = px.rectSize * float2(0.28, 0.26);
    float2 rel = px.local - px.rectSize * 0.5;
    float2 q = abs(rel) - (halfSize - float2(g.cornerRadius, g.cornerRadius));
    float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - g.cornerRadius;
    if (d > 1.5)
        discard;

    float mask = saturate(0.5 - d);
    float border = saturate(1.0 - abs(d) * 0.6) * 0.55;
    float3 behind = backdrop.sampleLod(px.screenUv, g.blurLod).rgb;
    float3 tinted = lerp(behind, g.tint.rgb, g.tint.a) + float3(0.7, 0.9, 1.0) * border;
    merge float4(tinted, mask) into e.target with blend mix;
}
