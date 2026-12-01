// The canvas's GPU particles (Docs/render-graph.md): one graph stack per live particle field.
// `simulate` steps every slot and gathers the live indices into `live`; `quad` draws an instanced quad
// per live particle (soft dot or note-strip glyph), and `mesh` draws an item's own triangles once per
// live particle when shaped (`meshTris > 0`).

// motion = position.xy, velocity.xy (item space)
// life   = age (negative while waiting to appear), lifespan, damping, angle
// colour = the effect's colour times the burst's tint
// look   = size in pixels, effect row, strip cell (-1 = soft dot), strip cells
struct Particle { float4 motion; float4 life; float4 colour; float4 look; };

// One triangle corner of a shaped particle mesh, in item space.
struct MeshCorner { float2 position; float2 uv; float4 colour; };

static const uint Capacity = 8192;
static const uint Samples = 32;
static const uint RowSize = 1 + Samples * 2;

[Host] [Size(Capacity)] List<Particle> particles;
[Host] List<float4> effects;
[Size(Capacity)] Gathered<uint> live;
[Host] List<MeshCorner> meshCorners;
Stored<uint> meshCopies;

uniform float4 pOrigin;
uniform float4 pAxes;
uniform float4 pModulate;
uniform float meshTris;

float4 sampleRow(uint start, float t)
{
    float x = saturate(t) * (Samples - 1);
    uint a = uint(floor(x));
    uint b = min(a + 1, Samples - 1);
    return lerp(effects[start + a], effects[start + b], x - a);
}

[Pass(1, over: 1)]
void clearLive(uint i)
{
    live.clear();
}

[Pass(64, over: Capacity)]
void simulate(uint i)
{
    Particle p = particles[i];
    if (p.life.x >= p.life.y)
        return;

    // Only the part of the step it was alive for moves it.
    float before = p.life.x;
    p.life.x += dt;
    float alive = min(p.life.x, p.life.y) - max(before, 0.0);
    if (alive > 0.0)
    {
        // Gravity, then damping, then the move.
        float2 gravity = effects[uint(p.look.y) * RowSize].xy;
        p.motion.zw += gravity * alive;
        float speed = length(p.motion.zw);
        if (p.life.z > 0.0 && speed > 0.0)
            p.motion.zw *= max(0.0, speed - p.life.z * alive) / speed;
        p.motion.xy += p.motion.zw * alive;
    }

    particles[i] = p;
    if (p.life.x >= 0.0 && p.life.x < p.life.y)
        live.add(i);
}

[Pass(1, over: 1)]
void countMesh(uint i)
{
    meshCopies = live.count * uint(meshTris);
}

[OrderDepth] [Draw(shade: particleLook, blend: mix, copies: live)]
ItemVertex quad(ItemVertex v)
{
    Particle p = particles[live[copy]];
    float t = p.life.x / p.life.y;
    uint row = uint(p.look.y) * RowSize;
    float4 ramp = sampleRow(row + 1, t);
    float scale = sampleRow(row + 1 + Samples, t).x;

    float2 corner = v.uv * 2.0 - 1.0;
    float s, c;
    sincos(p.life.w, s, c);
    float2 local = p.motion.xy + float2(corner.x * c - corner.y * s, corner.x * s + corner.y * c) * (0.5 * p.look.x * scale);
    v.position = pAxes.xy * local.x + pAxes.zw * local.y + pOrigin.xy;
    v.colour = p.colour * ramp * pModulate;
    v.local = p.look.zw;
    v.depth = 0.0;
    return v;
}

float4 particleLook(ItemInput i)
{
    // The soft dot: white, fading as (1 - distance)² to its rim.
    if (i.local.x < 0.0)
    {
        float fade = saturate(1.0 - length(i.uv * 2.0 - 1.0));
        return float4(i.vertexColour.rgb, i.vertexColour.a * fade * fade);
    }

    float2 uv = float2((i.local.x + i.uv.x) / i.local.y, i.uv.y);
    return itemTexture.Sample(uv) * i.vertexColour;
}

[OrderDepth] [Draw(shade: meshLook, blend: mix, copies: meshCopies)]
ItemVertex mesh(ItemVertex v)
{
    uint tris = max(uint(meshTris), 1u);
    uint tri = copy % tris;
    Particle p = particles[live[copy / tris]];
    uint k = v.index % 6;
    uint at = k < 3 ? k : 0;
    MeshCorner c = meshCorners[tri * 3 + at];

    float t = p.life.x / p.life.y;
    uint row = uint(p.look.y) * RowSize;
    float4 ramp = sampleRow(row + 1, t);
    float scale = sampleRow(row + 1 + Samples, t).x;

    float2 offset = (pAxes.xy * c.position.x + pAxes.zw * c.position.y) * (0.5 * p.look.x * scale);
    float s, cs;
    sincos(p.life.w, s, cs);
    offset = float2(offset.x * cs - offset.y * s, offset.x * s + offset.y * cs);
    v.position = pAxes.xy * p.motion.x + pAxes.zw * p.motion.y + pOrigin.xy + offset;
    v.uv = c.uv;
    v.colour = c.colour * p.colour * ramp * pModulate;
    v.depth = 0.0;
    return v;
}

float4 meshLook(ItemInput i)
{
    return itemTexture.Sample(i.uv) * i.vertexColour;
}

void graph()
{
    clearLive();
    simulate();
    if (meshTris > 0.5)
    {
        countMesh();
        mesh(frame);
    }
    else
    {
        quad(frame);
    }
}
