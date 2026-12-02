// Every lamp in the arena, laid out fresh each frame by one thread each. The fixed ones keep time with the music: the
// torches thump on every beat, the lamps on the map's pieces turn colour every bar and take turns flashing, and the
// beacons overhead chase round in fours. The wisps are each biome's weather: snow, dust, embers, fireflies.

static const uint Torches = 32, PieceLamps = 16, Beacons = 25;
static const uint MostWisps = 960;
static const uint TorchAt = 0;
static const uint PieceAt = TorchAt + Torches;
static const uint BeaconAt = PieceAt + PieceLamps;
static const uint MobAt = BeaconAt + Beacons;
static const uint ShotAt = MobAt + Mobs;
static const uint FlashAt = ShotAt + Shots;
static const uint WispAt = FlashAt + Flashes;
static const uint Lamps = 1109;       // WispAt + MostWisps, as a number the CPU sizes by

/// The weather: snowflakes, dust, embers or fireflies (the hall's wandering lamps), up to 960.
[Default(400)] uniform int wisps;
/// How hard the lights thump on the beat: 0 steady, 1 full.
[Default(1)] uniform float beatLights;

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

/// A thump on the beat, `share` of the light's strength (scaled by effectiveBeatLights).
float thump(float share, float every = 1, float decay = 0.3) => 1 - share * effectiveBeatLights() + share * effectiveBeatLights() * 2.2 * beats.pulse(every, decay);

Lamp torch(uint k, uint bi)
{
    uint side = k / 8, n = k % 8;
    float along = -1050 + n * 300;
    float3 at = side == 0 ? float3(-Inside + 24, -180, along) : side == 1 ? float3(Inside - 24, -180, along)
        : side == 2 ? float3(along, -180, -Inside + 24) : float3(along, -180, Inside - 24);
    float flicker = 0.8 + 0.2 * sin(time * 13 + k * 3.1) * sin(time * 7.3 + k);
    // City: sodium-vapour amber streetlamps (no neon). Sewer: flickering toxic fluorescent & rusty cage lamps.
    float3 sewerCol = (k & 1) == 0 ? float3(0.62, 0.82, 0.22) : float3(0.95, 0.48, 0.14);
    float3 flame = bi == City ? float3(1.0, 0.56, 0.18)
        : bi == Sewer ? sewerCol
        : float3[5](float3(1.0, 0.45, 0.12), float3(0.55, 0.75, 1.0), float3(1.0, 0.6, 0.2), float3(1.0, 0.25, 0.08),
        float3(1.0, 0.7, 0.35))[bi];
    return lamp(at, bi == City || bi == Sewer ? 420 : 380, flame * 1.65 * flicker * thump(0.45), 7);
}

/// A lamp on piece `k` (in one of its quarters): over its top, or hung on a tree's trunk; its colour turns every bar.
Lamp pieceLamp(uint k, uint bi)
{
    Slab box = boxes[FirstPiece + k * 4 + (k & 3)];
    if (box.look == Gone)
        return off();
    float3 middle = (box.lo + box.hi) * 0.5;
    float3 at = box.look == Bark ? float3(box.hi.x + 8, -90, middle.z) : float3(middle.x, box.lo.y - 34, middle.z);
    float turn = (uint(beats.index()) + k) % 2 == 0 ? thump(0.7) : thump(0.7) * 0.55;
    if (bi == City)
        return lamp(at, 280, float3(0.95, 0.58, 0.22) * 0.85 * turn, 5);
    if (bi == Sewer)
        return lamp(at, 280, float3(0.58, 0.78, 0.24) * 0.85 * turn, 5);
    float base = float[5](0.6, 0.62, 0.1, 0.05, 0.3)[bi];
    float hue = base + 0.18 * fmod(beats.index(4), 3);
    return lamp(at, 260, colours.oklch(0.75, 0.18, frac(hue)).rgb * 0.9 * turn, 5);
}

/// The beacons: a lamp grid under the roof chasing in fours, bursts out of the lava, or lights floating high outdoors.
Lamp beacon(uint k, uint bi)
{
    uint row = k / 5, column = k % 5;
    float3 at = float3(-960 + column * 480, Ceiling + 22, -960 + float(row) * 480);
    bool chased = (row + column) % 4 == uint(beats.index()) % 4;
    float chase = 0.35 + (chased ? 1.6 * effectiveBeatLights() * beats.pulse(1, 0.5) : 0);
    if (bi == Lava)
        return burst(k);
    if (bi == Hall)
        return lamp(at, 460, float3(0.55, 0.6, 0.9) * 0.6 * chase, 9);
    if (bi == Sewer)
        return lamp(at, 460, float3(0.68, 0.78, 0.35) * 0.55 * chase, 7);
    if (bi == City)
        return lamp(float3(at.x, -340, at.z), 520, float3(0.95, 0.62, 0.26) * 0.48 * chase, 6);
    float3 drift = float3(sin(time * 0.3 + k), sin(time * 0.5 + k * 2.3) * 0.3, cos(time * 0.4 + k * 1.3)) * 55;
    float hue = float[5](0, 0.62, 0.15, 0, 0.32)[bi] + 0.05 * sin(k * 1.9);
    return lamp(float3(at.x, -340, at.z) + drift, 520, colours.oklch(0.8, 0.12, hue).rgb * 0.55 * chase, 6);
}

Lamp wisp(uint k, uint bi)
{
    if (k >= uint(wisps))
        return off();
    float3 seed = random3(float2(k, 91));
    float3 speed = 0.05 + random3(float2(k, 17)) * 0.12;
    switch (bi)
    {
        case Snow:
        {
            // Snowflakes falling through the light, swaying as they go.
            float fall = frac(seed.y + time * (0.04 + speed.x * 0.4));
            float3 at = float3((seed.x - 0.5) * 1500 + sin(time * 0.9 + k) * 18, Ceiling + fall * 384, (seed.z - 0.5) * 1500 + cos(time * 0.7 + k) * 18);
            return lamp(at, 70, float3(0.6, 0.72, 1.0) * 0.35, 1.6);
        }
        case Desert:
        {
            // Dust blown along the ground in gusts.
            float x = wrap((seed.x - 0.5) * 1500 + time * (80 + speed.x * 600), -760, 760);
            float3 at = float3(x, -10 - seed.y * 140 + sin(time * 2 + k) * 8, (seed.z - 0.5) * 1500);
            return lamp(at, 90, float3(1.0, 0.65, 0.3) * 0.45, 1.2);
        }
        case Lava:
        {
            // Embers riding the heat up off the melt, cooling from yellow to red as they climb and go out.
            float rise = frac(seed.y + time * (0.06 + speed.x * 0.5));
            float2 curl = float2(sin(time * 1.3 + k + rise * 6), cos(time * 1.1 + k * 1.7 + rise * 5)) * (10 + rise * 40);
            float3 at = float3((seed.x - 0.5) * 1500 + curl.x, LavaLevel - rise * 380, (seed.z - 0.5) * 1500 + curl.y);
            float fade = (1 - rise) * (1 - rise);
            return lamp(at, 90, blackbody(0.95 - rise * 0.7) * 3 * fade, 1.4 * (1 - rise * 0.6));
        }
        case Meadow:
        {
            // Fireflies, each blinking on its own beat.
            float3 phase = seed * TAU + time * speed * TAU * 0.5;
            float3 at = float3(sin(phase.x) * 700, -20 - (sin(phase.y) * 0.5 + 0.5) * 140, cos(phase.z) * 700);
            float blink = beats.pulse(2, 0.4);
            blink = uint(beats.index() + seed.x * 8) % 4 == 0 ? blink : 0.15;
            return lamp(at, 110, float3(0.75, 1.0, 0.3) * 1.2 * blink, 2.2);
        }
        case City:
        {
            // Rising industrial steam / exhaust soot motes drifting up from street vents.
            float rise = frac(seed.y + time * (0.05 + speed.x * 0.35));
            float2 curl = float2(sin(time * 0.9 + k + rise * 4), cos(time * 0.8 + k * 1.3 + rise * 4)) * (16 + rise * 48);
            float3 at = float3((seed.x - 0.5) * 2400 + curl.x, -rise * 420, (seed.z - 0.5) * 2400 + curl.y);
            float fade = (1 - rise) * (1 - rise);
            return lamp(at, 95, float3(0.75, 0.52, 0.24) * 0.42 * fade, 1.3);
        }
        case Sewer:
        {
            // Rising toxic sewer gas spores & damp vapour motes over the sludge canal.
            float rise = frac(seed.y + time * (0.04 + speed.x * 0.28));
            float2 curl = float2(sin(time * 1.1 + k + rise * 5), cos(time * 0.9 + k * 1.7 + rise * 5)) * (14 + rise * 42);
            float3 at = float3((seed.x - 0.5) * 2400 + curl.x, LavaLevel - rise * 360, (seed.z - 0.5) * 2400 + curl.y);
            float fade = (1 - rise) * (1 - rise);
            return lamp(at, 95, float3(0.45, 0.72, 0.18) * 0.55 * fade, 1.4);
        }
        default:
        {
            float3 phase = seed * TAU + time * speed * TAU;
            float3 at = float3(sin(phase.x) * 700, lerp(-40, Ceiling + 40, sin(phase.y) * 0.5 + 0.5), cos(phase.z) * 700);
            float3 colour = colours.oklch(0.75, 0.2, frac(seed.x * 3.7 + beats.index(4) * 0.25)).rgb;
            return lamp(at, 120 + seed.y * 90, colour * (0.9 + 0.4 * seed.z), 3);
        }
    }
}

Lamp mobLamp(Mob m)
{
    if (m.alive == 0)
        return off();
    float glow = m.kind == Bomber ? 0.6 + 2.2 * beats.pulse(0.5, 0.5) : 1.4;
    // Articulated creature mesh is drawn by `creatures` (creatures.slang); bulb = 0 avoids drawing a sphere over it.
    return lamp(m.at, m.kind == Turret ? 300 : 240, colours.oklch(0.72, 0.22, frac(m.hue)).rgb * glow, 0);
}

[Pass(over: Lamps)]
void lightUp(uint i)
{
    uint bi = biomeNow();
    Lamp l = off();
    if (i < PieceAt)
        l = torch(i - TorchAt, bi);
    else if (i < BeaconAt)
        l = pieceLamp(i - PieceAt, bi);
    else if (i < MobAt)
        l = beacon(i - BeaconAt, bi);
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
        l = wisp(i - WispAt, bi);
    lamps[i] = l;
}
