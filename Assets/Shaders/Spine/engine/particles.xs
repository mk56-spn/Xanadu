module engine.particles;

// GPU-driven Particle Engine on the 3-Doll Spine (parity with Engine/particles/particles.xs):
// Doll 1 integrates gravity, damping, and lifespan; Doll 2 meshlet emits oriented screen-space quads
// or shaped particle meshes (MeshCorner triangles); Doll 3 shades soft dots, strip cells, or textured meshes.

public const uint ParticleSamples = 32u;
public const uint ParticleRowSize = 1u + ParticleSamples * 2u;

public component Particle {
    float4 motion;   // pos.xy, vel.xy (item/screen pixels)
    float4 life;     // age (negative while waiting), lifespan, damping, angle (rad)
    float4 colour;   // base rgba
    float4 look;     // sizePx, effectRow, stripCell (<0 = soft dot), stripCells
}

public struct ParticleEffectRow {
    float4 gravity;    // gx, gy, scaleStart, scaleEnd
    float4 rampStart;  // rgba at t=0
    float4 rampEnd;    // rgba at t=1
};

public struct ParticleMeshCorner {
    float2 position;
    float2 uv;
    float4 colour;
};

inbox ParticleEffectRow particleEffects[256];
inbox float4 particleRamps;
inbox ParticleMeshCorner particleMeshCorners;

[Default(0)] uniform uint particleUseRamps;
[Default(0)] uniform uint particleTexIdx;
[Default(0)] uniform uint particleMeshTris;
[Default(0, 0, 0, 0)] uniform float4 particleOrigin;
[Default(1, 0, 0, 1)] uniform float4 particleAxes;
[Default(1, 1, 1, 1)] uniform float4 particleModulate;

public float2 particleRot2(float2 v, float a) {
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

public float4 particleSampleRamp(uint start, float t) {
    float x = saturate(t) * float(ParticleSamples - 1u);
    uint a = uint(floor(x));
    uint b = min(a + 1u, ParticleSamples - 1u);
    return lerp(particleRamps[start + a], particleRamps[start + b], x - float(a));
}

float4 particleEvalColour(Particle p, float t) {
    if (particleUseRamps != 0u) {
        uint row = uint(p.look.y) * ParticleRowSize;
        return p.colour * particleSampleRamp(row + 1u, t) * particleModulate;
    }
    uint row = uint(p.look.y) & 255u;
    float4 ramp = lerp(particleEffects[row].rampStart, particleEffects[row].rampEnd, t);
    return p.colour * ramp * particleModulate;
}

float particleEvalScale(Particle p, float t) {
    if (particleUseRamps != 0u) {
        uint row = uint(p.look.y) * ParticleRowSize;
        return particleSampleRamp(row + 1u + ParticleSamples, t).x;
    }
    uint row = uint(p.look.y) & 255u;
    return lerp(particleEffects[row].gravity.z, particleEffects[row].gravity.w, t);
}

system particle_simulate
    each entity e (inout Particle p)
{
    if (p.life.x >= p.life.y) {
        despawn e;
        return;
    }

    float before = p.life.x;
    p.life.x += dt;
    float alive = min(p.life.x, p.life.y) - max(before, 0.0);
    if (alive > 0.0) {
        float2 grav = particleUseRamps != 0u
            ? particleRamps[uint(p.look.y) * ParticleRowSize].xy
            : particleEffects[uint(p.look.y) & 255u].gravity.xy;
        p.motion.zw += grav * alive;
        float speed = length(p.motion.zw);
        if (p.life.z > 0.0 && speed > 0.0)
            p.motion.zw *= max(0.0, speed - p.life.z * alive) / speed;
        p.motion.xy += p.motion.zw * alive;
    }
}

system particle_mesh
    each meshlet m (64 corners, 21 triangles) of entity e (in Particle p)
{
    uint tris = min(particleMeshTris, 21u);
    float2 invScreen = 2.0 / max(screenSize, float2(1.0, 1.0));
    float t = saturate(p.life.x / max(p.life.y, 1e-4));
    float scale = particleEvalScale(p, t);

    if (tris == 0u) {
        m.setCounts(4u, 2u);
        if (_tid.x == 0u) {
            float halfSz = max(0.5, 0.5 * p.look.x * max(scale, 0.05));
            float2 c0 = p.motion.xy + particleRot2(float2(-halfSz, -halfSz), p.life.w);
            float2 c1 = p.motion.xy + particleRot2(float2( halfSz, -halfSz), p.life.w);
            float2 c2 = p.motion.xy + particleRot2(float2( halfSz,  halfSz), p.life.w);
            float2 c3 = p.motion.xy + particleRot2(float2(-halfSz,  halfSz), p.life.w);

            float2 p0 = particleAxes.xy * c0.x + particleAxes.zw * c0.y + particleOrigin.xy;
            float2 p1 = particleAxes.xy * c1.x + particleAxes.zw * c1.y + particleOrigin.xy;
            float2 p2 = particleAxes.xy * c2.x + particleAxes.zw * c2.y + particleOrigin.xy;
            float2 p3 = particleAxes.xy * c3.x + particleAxes.zw * c3.y + particleOrigin.xy;

            m.setCorner(0u, float4(p0.x * invScreen.x - 1.0, 1.0 - p0.y * invScreen.y, 0.0, 1.0), float2(0.0, 0.0));
            m.setCorner(1u, float4(p1.x * invScreen.x - 1.0, 1.0 - p1.y * invScreen.y, 0.0, 1.0), float2(1.0, 0.0));
            m.setCorner(2u, float4(p2.x * invScreen.x - 1.0, 1.0 - p2.y * invScreen.y, 0.0, 1.0), float2(1.0, 1.0));
            m.setCorner(3u, float4(p3.x * invScreen.x - 1.0, 1.0 - p3.y * invScreen.y, 0.0, 1.0), float2(0.0, 1.0));
            m.setTriangle(0u, 0u, 1u, 2u);
            m.setTriangle(1u, 0u, 2u, 3u);
        }
    } else {
        m.setCounts(tris * 3u, tris);
        if (_tid.x < tris) {
            uint tri = _tid.x;
            float2 basePos = particleAxes.xy * p.motion.x + particleAxes.zw * p.motion.y + particleOrigin.xy;
            for (uint k = 0u; k < 3u; k++) {
                ParticleMeshCorner mc = particleMeshCorners[tri * 3u + k];
                float2 off = (particleAxes.xy * mc.position.x + particleAxes.zw * mc.position.y) * (0.5 * p.look.x * scale);
                off = particleRot2(off, p.life.w);
                float2 pos = basePos + off;
                m.setCorner(tri * 3u + k, float4(pos.x * invScreen.x - 1.0, 1.0 - pos.y * invScreen.y, 0.0, 1.0), mc.uv,
                    p.look.zw, float2(1.0, 1.0), float3(pos, mc.colour.a), mc.colour.rgb);
            }
            m.setTriangle(tri, tri * 3u, tri * 3u + 1u, tri * 3u + 2u);
        }
    }
    raster m;
}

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
