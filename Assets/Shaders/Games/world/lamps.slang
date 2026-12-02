// Every lamp in the world, laid out fresh each frame by a thread each: a lantern hung in every house and the fire in
// its hearth, the lamp posts along the roads and round the square, the braziers on the castle and the beacon on the
// watchtower, then the fight's lights (mobs, shots, blasts) and the wisps: fireflies over the meadows and the water
// at night, a few drifting motes in the sun by day. Most of them only matter at night, when the world goes dark.

static const uint HouseLampAt = 0;                  // two a house: its lantern and its hearth
static const uint PostLampAt = 128;
static const uint MarkLampAt = 192;                 // the castle's braziers, the tower's beacon, the stalls
static const uint MarkLamps = 16;
static const uint MobAt = 208;
static const uint ShotAt = 220;                     // MobAt + Mobs
static const uint FlashAt = 268;                    // ShotAt + Shots
static const uint WispAt = 284;                     // FlashAt + Flashes
static const uint MostWisps = 384;
static const uint Lamps = 668;                      // WispAt + MostWisps, as a number the CPU sizes by

/// How many fireflies and motes (up to 384).
[Default(300)] uniform int wisps;

struct Lamp
{
    float3 at;
    float radius;           // how far it reaches; 0 is off
    float3 colour;
    float bulb;             // the ball drawn round it; 0 is none
    uint body;              // 0: a glowing bulb; else a mob's hull, its kind + 1
    float3 stretch;         // the bulb's shape: x, y, z
};

[Size(Lamps)] List<Lamp> lamps;

Lamp lamp(float3 at, float radius, float3 colour, float bulb)
{
    Lamp l = { at, radius, colour, bulb, 0, float3(1) };
    return l;
}

Lamp off() => lamp(float3(0), 0, float3(0), 0);

float flicker(float k) => 0.82 + 0.18 * sin(time * 11 + k * 3.1) * sin(time * 6.7 + k * 1.3);

Lamp houseLamp(uint k)
{
    uint h = k / 2;
    if (h >= plan.houses)
        return off();
    House o = houses[h];
    float f = floorAlt(o);
    float night = lampsLit();
    if ((k & 1) == 0)
    {
        // The lantern hung from the middle of the room: dim by day, warm at night.
        if (o.style == Barn)
            return off();
        float3 at = float3(o.at.x, -(f + wallHeight(o) - 24), o.at.y);
        return lamp(at, 240, float3(1.0, 0.66, 0.32) * (0.25 + 1.6 * night) * flicker(k), 4.5);
    }
    // The hearth's fire, low in the chimney wall.
    uint chimney = ridgeAlongX(o) ? (o.door == 1 ? 0u : 1u) : (o.door == 3 ? 2u : 3u);
    if (o.style == Barn || o.style == Church || chimney == o.door)
        return off();
    float2 inward = inwardOf(chimney);
    float2 wall = o.at - inward * (abs(inward.x) > 0.5 ? o.extent.x : o.extent.y);
    float2 at = wall + inward * (WallThick + 46);
    return lamp(float3(at.x, -(f + 22), at.y), 190, float3(1.0, 0.42, 0.12) * (1.2 + 0.8 * night) * flicker(k * 7.7), 0);
}

Lamp postLamp(uint k)
{
    if (k >= plan.posts)
        return off();
    float4 p = posts[k];
    float on = lampsLit();
    if (on <= 0.01)
        return off();
    return lamp(float3(p.x, -(p.z + 114), p.y), 380, float3(1.0, 0.72, 0.38) * 1.5 * on * flicker(k * 2.3), 0);
}

Lamp markLamp(uint k)
{
    float night = lampsLit();
    if (k < 4)
    {
        // Braziers on the castle's corner towers.
        Place s = sites[Castle];
        float2 corner = s.at + float2((k & 1) != 0 ? 300 : -300, (k & 2) != 0 ? 300 : -300);
        return lamp(float3(corner.x, -(s.alt + 210 + 120), corner.y), 520, float3(1.0, 0.5, 0.18) * (0.3 + 2.0 * night) * flicker(k * 5.1), 10);
    }
    if (k == 4)
    {
        Place s = sites[Tower];
        return lamp(float3(s.at.x + 30, -(s.alt + 630), s.at.y + 30), 900, float3(1.0, 0.55, 0.2) * (0.3 + 1.8 * night) * flicker(9.3), 16);
    }
    if (k < 9)
    {
        // A lantern over each market stall.
        Place s = sites[Town];
        float t = float(k - 5) * TAU / 4 + 0.6;
        float2 at = s.at + float2(cos(t), sin(t)) * 200;
        return lamp(float3(at.x, -(s.alt + 92), at.y), 220, float3(1.0, 0.7, 0.35) * (0.1 + 1.3 * night) * flicker(k * 3.3), 3.5);
    }
    if (k == 9)
    {
        // The lodge's lamp by the tarn's shore.
        Place s = sites[Lodge];
        float2 at = s.at + normalize(Tarn - s.at) * 110;
        return lamp(float3(at.x, -(s.alt + 70), at.y), 300, float3(1.0, 0.68, 0.34) * 1.4 * night * flicker(17), 4);
    }
    return off();
}

Lamp wisp(uint k)
{
    if (k >= uint(wisps))
        return off();
    float night = lampsLit();
    float3 seed = random3(float2(k, 91));
    float3 speed = 0.05 + random3(float2(k, 17)) * 0.12;
    // They hang round you, wrapping round as you walk, so the meadow you're in always has its share.
    float2 home = (seed.xz - 0.5) * 2600;
    float2 at = player.at.xz + float2(wrap(home.x - player.at.x, -1300, 1300), wrap(home.y - player.at.z, -1300, 1300));
    float3 phase = seed * TAU + time * speed * TAU * 0.5;
    at += float2(sin(phase.x), cos(phase.z)) * 60;
    float ground = altitudeAt(at);
    if (night > 0.05)
    {
        // Fireflies, each blinking on its own slow pulse, thicker near the water.
        float near = 1 - smoothstep(200, 900, fromRiver(at));
        if (seed.y > 0.35 + near * 0.6)
            return off();
        float blink = smoothstep(0.55, 1.0, sin(time * (1.3 + seed.x) + seed.z * 40));
        float3 p = float3(at.x, -(ground + 18 + (sin(phase.y) * 0.5 + 0.5) * 90), at.y);
        return lamp(p, 110, float3(0.75, 1.0, 0.3) * 1.4 * blink * night, 1.3 * blink);
    }
    return off();
}

Lamp mobLamp(Mob m)
{
    if (m.alive == 0)
        return off();
    float glow = m.kind == Bomber ? 0.6 + 2.2 * sin(time * 9) * sin(time * 9) : 1.4;
    return lamp(m.at, m.kind == Turret ? 240 : 190, colours.oklch(0.7, 0.12, frac(m.hue)).rgb * glow * 0.55, 0);
}

[Pass(over: Lamps)]
void lightUp(uint i)
{
    Lamp l = off();
    if (i < PostLampAt)
        l = houseLamp(i - HouseLampAt);
    else if (i < MarkLampAt)
        l = postLamp(i - PostLampAt);
    else if (i < MobAt)
        l = markLamp(i - MarkLampAt);
    else if (i < ShotAt)
        l = mobLamp(mobs[i - MobAt]);
    else if (i < FlashAt)
    {
        Shot s = shots[i - ShotAt];
        if (s.life > 0)
            l = s.from == Yours ? lamp(s.at, 230, float3(1.0, 0.85, 0.45) * 1.8, 0)
                : s.from == Orb ? lamp(s.at, 260, float3(0.7, 0.3, 1.0) * 2.2, 0)
                : lamp(s.at, 190, float3(1.0, 0.15, 0.25) * 2.0, 0);
    }
    else if (i < WispAt)
    {
        Flash f = flashes[i - FlashAt];
        if (f.age < 1 && f.size > 0)
        {
            float fade = (1 - f.age) * (1 - f.age);
            l = lamp(f.at, (90 + 260 * f.age) * f.size, f.colour * 5 * fade, 0);
        }
    }
    else
        l = wisp(i - WispAt);
    lamps[i] = l;
}
