module engine.particles.frag;
use engine.particles;

// Doll 3 Fragment: shades soft quadratic radial dots, sprite-strip cells, or textured particle meshes.
[OrderDepth]
system particle_look
    each fragment px of entity e (in Particle p)
{
    if (p.life.x < 0.0 || p.life.x >= p.life.y)
        discard;

    float t = saturate(p.life.x / max(p.life.y, 1e-4));
    float4 tint = particleEvalColour(p, t);

    float4 result;
    if (particleMeshTris > 0u) {
        float4 mc = float4(px.normal, px.worldPos.z);
        result = (particleTexIdx != 0u ? sampleTexture(particleTexIdx, px.uv) : float4(1.0, 1.0, 1.0, 1.0)) * mc * tint;
    } else if (p.look.z < 0.0) {
        float fade = saturate(1.0 - length(px.uv * 2.0 - 1.0));
        result = float4(tint.rgb, tint.a * fade * fade);
    } else {
        float cells = max(p.look.w, 1.0);
        float2 uv = float2((p.look.z + px.uv.x) / cells, px.uv.y);
        result = (particleTexIdx != 0u ? sampleTexture(particleTexIdx, uv) : float4(1.0, 1.0, 1.0, 1.0)) * tint;
    }
    merge result into e.target with blend mix;
}
