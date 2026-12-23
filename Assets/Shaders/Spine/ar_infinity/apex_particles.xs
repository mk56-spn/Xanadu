module ar_infinity.apex_particles;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using ar_infinity.shapes;
using ar_infinity.apex as apex;

// Persistent GPU physics particles for the Apex skin: when sliders dissolve (or as their ball moves, or circles pop), embers detach
// from the actual curve coordinates, fall under gravity, and PHYSICALLY BOUNCE & SLIDE off the waiting hit circles below them.
//
// Call MakeParticles once in Start, and Update after draw.DrawMap in Frame.

const uint MostParticles = 384;
const float BaseGravity = 980;
const float FloorY = 1070;

/// Personal shader settings declared by the Apex skin, editable from the Apex card in the settings popup.
public singleton Settings { float density = 1.0; float gravityScale = 1.0; float bounce = 0.42; }

component EmberSlot { uint index; }
component EmberState {
    float2 pos;
    float2 vel;
    float age;
    float life;
    float size;
    float heat;
    float alive;
}
prefab Ember { EmberSlot; EmberState; DrawRect; DrawOrder(1); }

public void MakeParticles()
{
    for (uint i = 0; i < MostParticles; i++) {
        EmberState st = {};
        cmd.Spawn(Ember, EmberSlot(i), st);
    }
}

float hash1(float n) { return frac(sin(n * 127.1 + 311.7) * 43758.5453); }

public void Update()
{
    StepEmber();
}

void StepEmber(in EmberSlot s, ref EmberState p, ref DrawRect r)
{
    r.rect = 0;
    if (map.Map.skin != map.Apex || !draw.Song.playing || map.Map.many == 0 || s.index >= uint(Settings.density * MostParticles + 0.5)) {
        p.alive = 0;
        return;
    }

    float scale = screenSize.x / 1920;
    float time = draw.Song.time;
    float stepDt = clamp(dt, 0.0, 0.04);

    if (p.alive > 0.5 && p.age < p.life) {
        p.age += stepDt;
        p.vel.y += BaseGravity * Settings.gravityScale * stepDt;
        // Subtle curl drift so embers shimmer as they fall.
        p.vel.x += sin(p.pos.y * 0.022 + s.index * 1.37 + time * 3.5) * 140 * stepDt;
        p.vel.x *= exp(-0.75 * stepDt);
        p.pos += p.vel * stepDt;

        // Real 2D collision with the waiting hit circles below! Embers bounce, spark, and roll around their rims.
        float rad = circleRadius();
        uint startIdx = draw.Song.next;
        uint endIdx = min(draw.Song.last, startIdx + 24);
        for (uint j = startIdx; j < endIdx; j++) {
            map.HitObject o = map.objects[j];
            if (map.isSpinner(o)) continue;
            float2 d = p.pos - o.head;
            float dist2 = dot(d, d);
            float hitR = rad + p.size * 0.7;
            if (dist2 < hitR * hitR && dist2 > 1e-4) {
                float dist = sqrt(dist2);
                float2 n = d / dist;
                p.pos = o.head + n * hitR;
                float vn = dot(p.vel, n);
                if (vn < 0) {
                    p.vel -= (1 + Settings.bounce) * vn * n;
                    p.vel *= 0.86;              // gentle rim friction
                    p.heat = min(p.heat + 0.35, 1.0);
                }
            }
        }

        // Playfield floor bounce.
        if (p.pos.y > FloorY - p.size) {
            p.pos.y = FloorY - p.size;
            if (p.vel.y > 0) p.vel.y = -p.vel.y * 0.32;
            p.vel.x *= 0.80;
        }
        p.pos.x = clamp(p.pos.x, 8.0, 1912.0);
        p.heat = max(p.heat - stepDt * 0.42, 0.0);

        float left = saturate(1 - p.age / max(p.life, 0.01));
        float around = p.size * (2.2 + 0.8 * p.heat) * (0.45 + 0.55 * left) + 2;
        r.rect = float4(p.pos - around, around * 2, around * 2) * scale;
        return;
    }

    // Dead slot: try to spawn directly from a dissolving slider curve, a moving slider ball, or a freshly tapped circle!
    p.alive = 0;
    uint span = max(draw.Song.next - draw.Song.first + 2, 1);
    float seed = s.index * 3.17 + time * 59.3;
    uint cand = draw.Song.first + (uint(hash1(seed) * 16384.0) % span);
    if (cand >= map.Map.many) return;

    map.HitObject o = map.objects[cand];
    if (map.isSpinner(o)) return;

    bool spawned = false;
    float2 at = 0, vel = 0;
    float size = 5, life = 1.6, heat = 1.0;

    if (map.isSlider(o) && time >= o.end - 0.06 && time <= o.end + 0.32) {
        // Dissolving slider! Detach directly from a point on its real curve geometry.
        uint pieces = map.piecesOf(o);
        uint k = min(uint(hash1(seed + 1.1) * float(pieces + 1)), pieces);
        float2 pt = map.curves[o.curve + k];
        float ang = hash1(seed + 2.3) * 6.2831853;
        float spread = hash1(seed + 3.7) * circleRadius() * 0.82;
        at = pt + float2(cos(ang), sin(ang)) * spread;
        vel = float2((hash1(seed + 4.9) - 0.5) * 190, -40 - hash1(seed + 5.7) * 160);
        size = lerp(4.0, 9.5, hash1(seed + 6.1));
        life = lerp(1.1, 2.3, hash1(seed + 7.3));
        heat = lerp(0.7, 1.0, hash1(seed + 8.9));
        spawned = true;
    } else if (map.isSlider(o) && time >= o.start && time < o.end) {
        // Active slider ball shedding glowing sparks as it glides.
        float2 ballPos = map.balls[cand].xy;
        if (ballPos.x > 0 && ballPos.y > 0) {
            float ang = hash1(seed + 2.1) * 6.2831853;
            at = ballPos + float2(cos(ang), sin(ang)) * (circleRadius() * 0.35 * hash1(seed + 3.1));
            vel = float2((hash1(seed + 4.2) - 0.5) * 240, -120 - hash1(seed + 5.4) * 180);
            size = lerp(3.0, 6.5, hash1(seed + 6.8));
            life = lerp(0.6, 1.25, hash1(seed + 7.7));
            heat = 0.95;
            spawned = true;
        }
    } else if (!map.isSlider(o) && time >= o.start && time <= o.start + 0.14) {
        // Tapped circle bursting into falling shards from its rim.
        float ang = hash1(seed + 1.9) * 6.2831853;
        at = o.head + float2(cos(ang), sin(ang)) * (circleRadius() * 0.92);
        vel = float2(cos(ang), sin(ang)) * lerp(90, 260, hash1(seed + 2.7)) + float2(0, -100);
        size = lerp(3.5, 7.5, hash1(seed + 3.9));
        life = lerp(0.8, 1.7, hash1(seed + 4.5));
        heat = 0.88;
        spawned = true;
    }

    if (!spawned) return;
    p.pos = at;
    p.vel = vel;
    p.age = 0;
    p.life = life;
    p.size = size;
    p.heat = heat;
    p.alive = 1;
    float around = p.size * 3.0 + 2;
    r.rect = float4(p.pos - around, around * 2, around * 2) * scale;
}

/// Soft glowing ember sprite: white-hot core fading through molten gold/amber to iridescent cyan/magenta.
[Blend(Premultiplied)]
colour EmberLook(in EmberState p, Ember, Pixel px)
{
    if (p.alive < 0.5) return 0;
    float scale = screenSize.x / 1920;
    float r = length(px.local) / max(scale, 1e-4);
    float left = saturate(1 - p.age / max(p.life, 0.01));
    float sz = p.size * (0.45 + 0.55 * left);
    float core = saturate(1 - r / max(sz, 0.5));
    float glow = saturate(1 - r / max(sz * 2.8, 1.0));
    float3 cool = apex.prism(0.15 + p.age * 0.45);
    float3 hot = lerp(float3(1.0, 0.46, 0.10), float3(1.0, 0.96, 0.78), p.heat);
    float3 col = lerp(cool, hot, saturate(0.35 + 0.65 * left));
    float a = (0.95 * core * core + 0.36 * glow * glow) * left;
    return float4(col * a, a * 0.55);
}
