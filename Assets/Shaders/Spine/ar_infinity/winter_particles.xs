module ar_infinity.winter_particles;
using ar_infinity.map as map;
using ar_infinity.draw as draw;
using ar_infinity.shapes;
using ar_infinity.winter as winter;

// Tumbling, swaying 6-pointed crystalline snowflakes for the Winter skin: gentle ambient snowfall drifts across the low-poly
// snowscape while dissolving sliders and tapped circles shed extra snow flurries. Flakes softly deflect and slide off the waiting
// hit circles below them.
//
// Call MakeSnow once in Start, and Update after draw.DrawMap in Frame.

const uint MostFlakes = 320;
const float Gravity = 115;

component FlakeSlot { uint index; }
component FlakeState {
    float2 pos;
    float2 vel;
    float turn;
    float spin;
    float size;
    float age;
    float life;
    float phase;
    float alive;
}
prefab Flake { FlakeSlot; FlakeState; DrawRect; DrawOrder(1); }

public void MakeSnow()
{
    for (uint i = 0; i < MostFlakes; i++) {
        FlakeState st = {};
        cmd.Spawn(Flake, FlakeSlot(i), st);
    }
}

float hash1(float n) { return frac(sin(n * 127.1 + 311.7) * 43758.5453); }

public void Update()
{
    StepFlake();
}

void StepFlake(in FlakeSlot s, ref FlakeState f, ref DrawRect r)
{
    r.rect = 0;
    if (map.Map.skin != map.Winter || !draw.Song.playing) {
        f.alive = 0;
        return;
    }

    float scale = screenSize.x / 1920;
    float time = draw.Song.time;
    float stepDt = clamp(dt, 0.0, 0.04);

    if (f.alive > 0.5 && f.age < f.life) {
        f.age += stepDt;
        f.turn += f.spin * stepDt;

        // Gentle falling snow physics with lazy sinusoidal wind sway.
        float sway = sin(time * (1.2 + 0.5 * hash1(s.index + 0.7)) + f.phase) * 58;
        f.vel.y = lerp(f.vel.y, Gravity + f.size * 5.2, 1 - exp(-2.2 * stepDt));
        f.vel.x = lerp(f.vel.x, sway, 1 - exp(-2.0 * stepDt));
        f.pos += f.vel * stepDt;

        // Gently bounce and slide around waiting hit circles below!
        float rad = circleRadius();
        uint startIdx = draw.Song.next;
        uint endIdx = min(draw.Song.last, startIdx + 20);
        for (uint j = startIdx; j < endIdx; j++) {
            map.HitObject o = map.objects[j];
            if (map.isSpinner(o)) continue;
            float2 d = f.pos - o.head;
            float dist2 = dot(d, d);
            float hitR = rad + f.size * 0.65;
            if (dist2 < hitR * hitR && dist2 > 1e-4) {
                float dist = sqrt(dist2);
                float2 n = d / dist;
                f.pos = o.head + n * hitR;
                float vn = dot(f.vel, n);
                if (vn < 0) f.vel -= 1.24 * vn * n;     // soft snowy deflection
                f.spin *= 0.96;
            }
        }

        // Respawn ambient flakes cleanly when they drift past the bottom.
        if (f.pos.y > 1100 || f.pos.x < -30 || f.pos.x > 1950) {
            f.alive = 0;
            return;
        }

        float around = f.size * 1.45 + 2;
        r.rect = float4(f.pos - around, around * 2, around * 2) * scale;
        return;
    }

    // Dead slot: first third of flakes provide continuous peaceful snowfall; remaining two thirds burst from dissolving sliders/circles!
    float seed = s.index * 5.31 + time * 47.9;
    bool ambient = (s.index % 3) == 0;
    float2 at = 0, vel = 0;
    float size = 8, life = 9.0;
    bool spawned = false;

    if (ambient) {
        at = float2(hash1(seed + 1.1) * 1920.0, -18.0 - hash1(seed + 2.3) * 120.0);
        // On initial fill, scatter gently across the whole screen height so snowfall is immediately lush!
        if (f.age == 0 && f.life == 0) at.y = hash1(seed + 8.1) * 1060.0;
        vel = float2((hash1(seed + 3.1) - 0.5) * 40, lerp(65, 130, hash1(seed + 4.3)));
        size = lerp(4.5, 15.5, hash1(seed + 5.7));
        life = lerp(7.0, 14.0, hash1(seed + 6.9));
        spawned = true;
    } else if (map.Map.many > 0) {
        uint span = max(draw.Song.next - draw.Song.first + 2, 1);
        uint cand = draw.Song.first + (uint(hash1(seed) * 16384.0) % span);
        if (cand < map.Map.many) {
            map.HitObject o = map.objects[cand];
            if (!map.isSpinner(o)) {
                if (map.isSlider(o) && time >= o.end - 0.05 && time <= o.end + 0.34) {
                    uint pieces = map.piecesOf(o);
                    uint k = min(uint(hash1(seed + 1.3) * float(pieces + 1)), pieces);
                    float ang = hash1(seed + 2.4) * 6.2831853;
                    at = map.curves[o.curve + k] + float2(cos(ang), sin(ang)) * (circleRadius() * 0.72 * hash1(seed + 3.2));
                    vel = float2((hash1(seed + 4.5) - 0.5) * 120, -25 - hash1(seed + 5.1) * 85);
                    size = lerp(6.0, 14.5, hash1(seed + 6.2));
                    life = lerp(2.2, 4.8, hash1(seed + 7.4));
                    spawned = true;
                } else if (!map.isSlider(o) && time >= o.start && time <= o.start + 0.14) {
                    float ang = hash1(seed + 1.9) * 6.2831853;
                    at = o.head + float2(cos(ang), sin(ang)) * (circleRadius() * 0.90);
                    vel = float2(cos(ang), sin(ang)) * lerp(45, 145, hash1(seed + 2.7)) + float2(0, -40);
                    size = lerp(5.5, 13.0, hash1(seed + 3.9));
                    life = lerp(1.8, 3.6, hash1(seed + 4.5));
                    spawned = true;
                }
            }
        }
    }

    if (!spawned) return;
    f.pos = at;
    f.vel = vel;
    f.turn = hash1(seed + 9.2) * 6.2831853;
    f.spin = (hash1(seed + 9.7) - 0.5) * 2.2;
    f.size = size;
    f.age = 0;
    f.life = life;
    f.phase = hash1(seed + 10.3) * 6.2831853;
    f.alive = 1;
    float around = f.size * 1.45 + 2;
    r.rect = float4(f.pos - around, around * 2, around * 2) * scale;
}

/// Renders either a sharp tumbling 6-pointed ice crystal (large flakes) or a soft bokeh snow dot (distant small flakes).
[Blend(Premultiplied)]
colour FlakeLook(in FlakeState f, Flake, Pixel px)
{
    if (f.alive < 0.5) return 0;
    float scale = screenSize.x / 1920;
    float s = sin(f.turn), c = cos(f.turn);
    float2 q = float2(c * px.local.x + s * px.local.y, c * px.local.y - s * px.local.x) / max(scale, 1e-4);
    float r = length(q);
    float fadeIn = saturate(f.age / 0.35);
    float fadeOut = saturate((f.life - f.age) / 0.65);
    float alpha = fadeIn * fadeOut;

    float crystal = f.size >= 8.0 ? winter.snowflakeMask(q, f.size) : saturate(1 - r / max(f.size * 0.55, 0.5));
    float halo = saturate(1 - r / max(f.size * 1.25, 1.0));
    float3 col = lerp(float3(0.72, 0.89, 1.0), float3(1.0, 1.0, 1.0), crystal);
    float a = (0.90 * crystal + 0.16 * halo * halo) * alpha;
    return float4(col * a, a * 0.72);
}
