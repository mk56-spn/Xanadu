module engine.particles;

// GPU-driven Particle Engine on the 3-Doll Spine:
// Doll 1 integrates gravity, damping, and lifespan; Doll 2 meshlet emits oriented screen-space quads;
// Doll 3 shades soft quadratic radial dots or sprite-strip cells.

public component Particle {
    float4 motion;   // pos.xy, vel.xy (screen pixels)
    float4 life;     // age, lifespan, damping, angle (rad)
    float4 colour;   // base rgba
    float4 look;     // sizePx, effectRow, stripCell (<0 = soft dot), stripCells
}

public struct ParticleEffectRow {
    float4 gravity;    // gx, gy, scaleStart, scaleEnd
    float4 rampStart;  // rgba at t=0
    float4 rampEnd;    // rgba at t=1
}

inbox ParticleEffectRow particleEffects[256];

float2 rot2(float2 v, float a)
{
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

system particle_simulate
    each entity e (inout Particle p)
{
    if (p.life.x >= p.life.y)
    {
        despawn e;
        return;
    }

    float before = p.life.x;
    p.life.x += dt;
    float alive = min(p.life.x, p.life.y) - max(before, 0.0);
    if (alive > 0.0)
    {
        uint row = uint(p.look.y) & 255u;
        float2 grav = particleEffects[row].gravity.xy;
        p.motion.zw += grav * alive;
        float speed = length(p.motion.zw);
        if (p.life.z > 0.0 && speed > 0.0)
            p.motion.zw *= max(0.0, speed - p.life.z * alive) / speed;
        p.motion.xy += p.motion.zw * alive;
    }
}

system particle_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in Particle p)
{
    m.setCounts(4u, 2u);
    if (_tid.x == 0u)
    {
        float t = saturate(p.life.x / max(p.life.y, 1e-4));
        uint row = uint(p.look.y) & 255u;
        float scale = lerp(particleEffects[row].gravity.z, particleEffects[row].gravity.w, t);
        float halfSz = max(0.5, 0.5 * p.look.x * max(scale, 0.05));
        float2 invScreen = 2.0 / max(screenSize, float2(1.0, 1.0));

        float2 c0 = p.motion.xy + rot2(float2(-halfSz, -halfSz), p.life.w);
        float2 c1 = p.motion.xy + rot2(float2( halfSz, -halfSz), p.life.w);
        float2 c2 = p.motion.xy + rot2(float2( halfSz,  halfSz), p.life.w);
        float2 c3 = p.motion.xy + rot2(float2(-halfSz,  halfSz), p.life.w);

        m.setCorner(0u, float4(c0.x * invScreen.x - 1.0, 1.0 - c0.y * invScreen.y, 0.0, 1.0), float2(0.0, 0.0));
        m.setCorner(1u, float4(c1.x * invScreen.x - 1.0, 1.0 - c1.y * invScreen.y, 0.0, 1.0), float2(1.0, 0.0));
        m.setCorner(2u, float4(c2.x * invScreen.x - 1.0, 1.0 - c2.y * invScreen.y, 0.0, 1.0), float2(1.0, 1.0));
        m.setCorner(3u, float4(c3.x * invScreen.x - 1.0, 1.0 - c3.y * invScreen.y, 0.0, 1.0), float2(0.0, 1.0));
        m.setTriangle(0u, 0u, 1u, 2u);
        m.setTriangle(1u, 0u, 2u, 3u);
    }
    raster m;
}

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
