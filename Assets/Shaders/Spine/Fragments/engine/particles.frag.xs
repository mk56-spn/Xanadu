module engine.particles.frag;
use engine.particles;

// Doll 3 Fragment: shades soft quadratic radial dots or sprite-strip cells for Particle entities.
system particle_look
    each fragment px of entity e (in Particle p)
{
    if (p.life.x < 0.0 || p.life.x >= p.life.y)
        discard;

    float t = saturate(p.life.x / max(p.life.y, 1e-4));
    uint row = uint(p.look.y) & 255u;
    float4 ramp = lerp(particleEffects[row].rampStart, particleEffects[row].rampEnd, t);
    float4 tint = p.colour * ramp;

    float fade = saturate(1.0 - length(px.uv * 2.0 - 1.0));
    merge float4(tint.rgb, tint.a * fade * fade) into e.target with blend mix;
}
