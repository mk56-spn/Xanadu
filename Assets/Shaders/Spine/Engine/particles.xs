module engine.particles;

public component Particle {
    float4 motion;   // pos.xy, vel.xy
    float4 life;     // age, lifespan, damping, angle
    float4 colour;   // rgba
    float4 look;     // size, effectRow, stripCell, stripCells
}

public struct ParticleEffectRow {
    float4 gravity;
    float4 tint;
}

inbox ParticleEffectRow particleEffects[256];

system particle_simulate
    each entity e (inout Particle p)
{
    if (p.life.x >= p.life.y)
        return;

    float before = p.life.x;
    p.life.x += dt;
    float alive = min(p.life.x, p.life.y) - max(before, 0.0);
    if (alive > 0.0)
    {
        float2 gravity = float2(0.0, 980.0);
        p.motion.zw += gravity * alive;
        float speed = length(p.motion.zw);
        if (p.life.z > 0.0 && speed > 0.0)
            p.motion.zw *= max(0.0, speed - p.life.z * alive) / speed;
        p.motion.xy += p.motion.zw * alive;
    }
}

system particle_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in Particle p)
{
    raster m;
}

system particle_look
    each fragment px of entity e (in Particle p)
{
    float fade = saturate(1.0 - length(px.uv * 2.0 - 1.0));
    merge float4(p.colour.rgb, p.colour.a * fade * fade) into e.target with blend mix;
}
