// Procedural .kkrieger-style articulated biomechanical creatures and directional energy projectiles.
// Replaces plain sphere mobs and bullets with 16-part articulated spline/limb meshes (segmented chitin, joint rings,
// animated legs, mandibles, wings, rotary barrels, glowing cores/eyes) and velocity-aligned plasma bolts/lances.

static const uint CreatureParts = 16;
static const uint MostCreatureParts = Mobs * CreatureParts;

// Material kinds for creature parts.
static const uint PartChitin = 0;       // dark organic/armored carapace with noise ridges
static const uint PartMetal = 1;        // brushed gunmetal barrels, joints, blades
static const uint PartCore = 2;         // pulsing emissive energy core / visor / eye
static const uint PartStriped = 3;      // dark armor with glowing biomechanical energy seams

struct Segment
{
    float3 a;           // start joint (world)
    float r0;           // radius at a
    float3 b;           // end joint (world)
    float r1;           // radius at b
    float bulge;        // mid-segment organic swell (>1 swells, <1 pinches)
    uint mat;           // PartChitin, PartMetal, PartCore, PartStriped
    float3 tint;        // creature accent/energy colour
    uint active;
};

/// Builds an orthonormal basis (right, up, fwd) from forward direction `fwd` (y-down world).
void basisFrom(float3 fwd, out float3 right, out float3 up)
{
    float3 f = normalize(fwd + float3(0, 0, 1e-5));
    float3 refUp = abs(f.y) < 0.92 ? float3(0, -1, 0) : float3(1, 0, 0);
    right = normalize(cross(refUp, f));
    up = cross(f, right);
}

Segment segOff()
{
    Segment s = { float3(0), 0, float3(0), 0, 1, 0, float3(0), 0 };
    return s;
}

Segment seg(float3 a, float3 b, float r0, float r1, float bulge, uint mat, float3 tint)
{
    Segment s = { a, r0, b, r1, bulge, mat, tint, 1 };
    return s;
}

/// Computes articulated world-space segment `part` (0..15) for mob `mobIdx`.
Segment creatureSegment(uint mobIdx, uint part)
{
    Mob m = mobs[mobIdx];
    if (m.alive == 0u)
        return segOff();

    float3 eyePos = player.at - float3(0, EyeHeight, 0);
    float3 toEye = eyePos - m.at;
    float3 flatFwd = float3(toEye.x, 0, toEye.z);
    float3 fwd = m.kind == Bomber && dot(m.velocity, m.velocity) > 100.0
        ? normalize(m.velocity)
        : (dot(flatFwd, flatFwd) > 1.0 ? normalize(flatFwd) : float3(0, 0, 1));
    float3 right, up;
    basisFrom(fwd, right, up);
    // For y-down world, ensure `up` points toward -Y (skyward).
    if (up.y > 0) { up = -up; right = -right; }

    float3 accent = colours.oklch(0.74, 0.22, frac(m.hue)).rgb;
    float pulse = beats.pulse(1, 0.35);
    float fastPulse = beats.pulse(0.5, 0.45);
    float3 c = m.at;
    float ph = time * 6.5 + float(mobIdx) * 1.9;

    // 1. ARACHNID HOPPER: segmented spider-bug with 4 articulated 2-jointed legs, mandibles, and glowing abdomen core.
    if (m.kind == Hopper)
    {
        float air = saturate(-m.velocity.y / 380.0);
        float bob = sin(ph * 1.4) * 2.5 * (1.0 - air);
        c += up * bob;
        float snap = sin(ph * 2.2) * 0.35;
        if (part == 0)  // Bulging segmented abdomen
            return seg(c - fwd * 6.0 + up * 4.0, c - fwd * 28.0 + up * 8.0, 10.0, 14.0, 1.35, PartStriped, accent);
        if (part == 1)  // Armored thorax
            return seg(c - fwd * 8.0, c + fwd * 12.0, 11.0, 9.5, 1.15, PartChitin, accent);
        if (part == 2)  // Angular head + glowing visor
            return seg(c + fwd * 10.0, c + fwd * 21.0 - up * 2.0, 8.0, 5.5, 1.1, PartCore, accent * 1.6);
        if (part == 3 || part == 4)  // Snapping mandibles
        {
            float side = part == 3 ? -1.0 : 1.0;
            float3 base = c + fwd * 17.0 + right * (side * 5.0) - up * 3.0;
            float3 tip = base + fwd * 13.0 + right * (side * (3.5 - snap * 4.0)) - up * 4.0;
            return seg(base, tip, 3.2, 0.8, 1.0, PartMetal, accent);
        }
        if (part == 5)  // Glowing dorsal venom sac
            return seg(c - fwd * 12.0 + up * 12.0, c - fwd * 24.0 + up * 13.0, 5.0, 4.0, 1.3, PartCore, accent * (1.2 + pulse));
        if (part >= 6 && part <= 13)  // 4 articulated 2-jointed legs (6..9 femurs, 10..13 tibias)
        {
            uint leg = (part - 6) % 4;
            bool isTibia = part >= 10;
            float side = (leg & 1) == 0 ? -1.0 : 1.0;
            float fore = leg < 2 ? 1.0 : -1.0;
            float gait = sin(ph * 1.8 + float(leg) * 1.57) * (1.0 - air * 0.7);
            float lift = max(cos(ph * 1.8 + float(leg) * 1.57), 0.0) * 7.0 * (1.0 - air);
            float3 hip = c + right * (side * 9.0) + fwd * (fore * 6.0);
            float3 knee = hip + right * (side * 19.0) + fwd * (fore * 9.0 + gait * 7.0) + up * (12.0 + lift - air * 8.0);
            float3 foot = hip + right * (side * 27.0) + fwd * (fore * 13.0 + gait * 10.0) - up * (16.0 - lift + air * 10.0);
            return isTibia
                ? seg(knee, foot, 3.0, 1.1, 0.9, PartMetal, accent)
                : seg(hip, knee, 4.2, 3.0, 1.15, PartChitin, accent);
        }
        // 14..15: Dorsal chitin spikes
        float side = part == 14 ? -1.0 : 1.0;
        return seg(c - fwd * 4.0 + right * (side * 6.0) + up * 8.0,
                   c - fwd * 16.0 + right * (side * 12.0) + up * 22.0, 3.2, 0.6, 0.95, PartMetal, accent);
    }

    // 2. WRAITH DRONE: hovering biomechanical sentinel with swept wing-blades, twin cannons, and sinuous tentacles.
    if (m.kind == Drone)
    {
        float bank = clamp(dot(m.velocity, right) * 0.002, -0.4, 0.4);
        float3 bRight = normalize(right + up * bank);
        float3 bUp = normalize(up - right * bank);
        if (part == 0)  // Armored central skull-chassis
            return seg(c - fwd * 14.0, c + fwd * 14.0, 11.0, 13.0, 1.25, PartChitin, accent);
        if (part == 1)  // Glowing cyclops optical lens
            return seg(c + fwd * 11.0, c + fwd * 18.0, 7.5, 4.5, 1.1, PartCore, accent * (1.6 + pulse * 0.8));
        if (part == 2 || part == 3)  // Swept armored wing-blades
        {
            float side = part == 2 ? -1.0 : 1.0;
            float flap = sin(ph * 0.9) * 5.0;
            return seg(c + bRight * (side * 11.0) + bUp * 2.0,
                       c + bRight * (side * 36.0) - fwd * 14.0 + bUp * (10.0 + flap), 6.5, 1.4, 1.1, PartStriped, accent);
        }
        if (part == 4 || part == 5)  // Lower wing stabilizers
        {
            float side = part == 4 ? -1.0 : 1.0;
            return seg(c + bRight * (side * 10.0) - bUp * 5.0,
                       c + bRight * (side * 25.0) - fwd * 8.0 - bUp * 16.0, 4.5, 1.2, 1.0, PartMetal, accent);
        }
        if (part == 6 || part == 7)  // Twin under-slung plasma cannons
        {
            float side = part == 6 ? -1.0 : 1.0;
            float3 base = c + bRight * (side * 11.0) - bUp * 8.0;
            return seg(base - fwd * 4.0, base + fwd * 22.0, 3.2, 2.0, 0.95, PartMetal, accent);
        }
        if (part >= 8 && part <= 11)  // 4 undulating BlobPipe whip-tentacles trailing behind
        {
            uint k = part - 8;
            float side = (k & 1) == 0 ? -1.0 : 1.0;
            float vert = k < 2 ? 1.0 : -1.0;
            float sway = sin(ph * 1.5 + float(k) * 1.4) * 7.0;
            float3 root = c - fwd * 12.0 + bRight * (side * 6.0) + bUp * (vert * 5.0);
            float3 tip = root - fwd * 28.0 + bRight * (side * 9.0 + sway) + bUp * (vert * 6.0 - 6.0);
            return seg(root, tip, 3.4, 0.8, 0.85, PartChitin, accent);
        }
        if (part == 12 || part == 13)  // Upper swept horns
        {
            float side = part == 12 ? -1.0 : 1.0;
            return seg(c + fwd * 4.0 + bRight * (side * 6.0) + bUp * 10.0,
                       c - fwd * 10.0 + bRight * (side * 14.0) + bUp * 24.0, 3.5, 0.7, 0.9, PartMetal, accent);
        }
        // 14..15: Rear thruster core pods
        float side = part == 14 ? -1.0 : 1.0;
        return seg(c - fwd * 10.0 + bRight * (side * 9.0), c - fwd * 20.0 + bRight * (side * 11.0), 4.0, 2.2, 1.1, PartCore, accent * 1.4);
    }

    // 3. OBELISK TURRET: tripod-anchored armored gun-platform with triple rotary barrels and flaring shield petals.
    if (m.kind == Turret)
    {
        float flare = 4.0 + 7.0 * pulse;
        if (part == 0)  // Heavy central armored column
            return seg(c - up * 24.0, c + up * 16.0, 15.0, 12.0, 1.15, PartChitin, accent);
        if (part >= 1 && part <= 3)  // 3 anchored tripod legs
        {
            float a = float(part - 1) * (TAU / 3.0) + 0.5;
            float3 dir = right * cos(a) + fwd * sin(a);
            return seg(c - up * 12.0 + dir * 10.0, c - up * 38.0 + dir * 28.0, 5.5, 2.5, 1.05, PartMetal, accent);
        }
        if (part == 4)  // Rotating armored gun-head
            return seg(c - fwd * 12.0 + up * 8.0, c + fwd * 16.0 + up * 8.0, 12.0, 10.0, 1.2, PartStriped, accent);
        if (part == 5)  // Glowing targeting eye
            return seg(c + fwd * 13.0 + up * 11.0, c + fwd * 21.0 + up * 11.0, 6.0, 4.0, 1.0, PartCore, accent * 1.8);
        if (part >= 6 && part <= 8)  // Triple rotary plasma barrels aimed at player
        {
            float a = float(part - 6) * (TAU / 3.0) + time * 3.0;
            float3 off = (right * cos(a) + up * sin(a)) * 6.5;
            return seg(c + fwd * 10.0 + up * 5.0 + off, c + fwd * 36.0 + up * 5.0 + off, 2.6, 2.0, 1.0, PartMetal, accent);
        }
        if (part >= 9 && part <= 12)  // 4 armored shield petals flaring on the beat
        {
            float a = float(part - 9) * (TAU * 0.25) + 0.785;
            float3 dir = right * cos(a) + fwd * sin(a);
            return seg(c - up * 4.0 + dir * 13.0, c + up * 22.0 + dir * (16.0 + flare), 6.0, 3.0, 1.1, PartStriped, accent);
        }
        // 13..15: 3 crackling crown spires
        float a = float(part - 13) * (TAU / 3.0) - time * 1.2;
        float3 dir = right * cos(a) + fwd * sin(a);
        return seg(c + up * 16.0 + dir * 8.0, c + up * 34.0 + dir * 4.0, 3.0, 0.8, 0.9, PartCore, accent * (1.3 + pulse));
    }

    // 4. SCARAB BOMBER: spiked diving plasma-demon with expanding rib-cage, blade wings, and lunging jaws.
    float swell = 1.0 + 0.35 * fastPulse;
    if (part == 0)  // Volatile beating plasma core
        return seg(c - fwd * 10.0, c + fwd * 10.0, 9.0 * swell, 9.0 * swell, 1.3, PartCore, accent * (1.8 + fastPulse * 2.0));
    if (part >= 1 && part <= 4)  // 4 curved armored rib-cage plates
    {
        float a = float(part - 1) * (TAU * 0.25) + time * 2.2;
        float3 dir = right * cos(a) + up * sin(a);
        return seg(c - fwd * 12.0 + dir * (10.0 * swell), c + fwd * 12.0 + dir * (12.0 * swell), 3.6, 2.8, 1.25, PartChitin, accent);
    }
    if (part == 5 || part == 6)  // Swept forward-angled blade-wings
    {
        float side = part == 5 ? -1.0 : 1.0;
        return seg(c + right * (side * 10.0), c + right * (side * 28.0) - fwd * 14.0 + up * 6.0, 5.0, 1.0, 1.05, PartStriped, accent);
    }
    if (part >= 7 && part <= 10)  // 4 trailing razor tail-spines
    {
        float a = float(part - 7) * (TAU * 0.25) + 0.785;
        float3 dir = right * cos(a) + up * sin(a);
        return seg(c - fwd * 9.0 + dir * 6.0, c - fwd * 30.0 + dir * 11.0, 3.0, 0.6, 0.9, PartMetal, accent);
    }
    if (part >= 11 && part <= 14)  // 4 lunging frontal jaws/fangs
    {
        float a = float(part - 11) * (TAU * 0.25) + 0.4;
        float3 dir = right * cos(a) + up * sin(a);
        return seg(c + fwd * 9.0 + dir * 7.0, c + fwd * 24.0 + dir * (5.0 + 3.0 * fastPulse), 2.8, 0.7, 0.95, PartMetal, accent);
    }
    // 15: Glowing frontal eye
    return seg(c + fwd * 10.0, c + fwd * 16.0, 4.5, 2.5, 1.0, PartCore, float3(1.0, 0.9, 0.5) * 2.2);
}

// ---- Tapered biomechanical BlobPipe segment mesh (26 corners, 48 triangles: 4 rings x 6 sides + 2 tips) -------------

/// Corner `k` (0..25) of a tapered biomechanical BlobPipe segment.
MeshVertex segmentCorner(Segment s, uint k)
{
    float3 axis = s.b - s.a;
    float len = max(length(axis), 1e-3);
    float3 dir = axis / len;
    float3 t1, t2;
    basisFrom(dir, t1, t2);

    float3 p, n;
    if (k == 0u)
    {
        p = s.a - dir * (s.r0 * 0.45);
        n = -dir;
    }
    else if (k == 25u)
    {
        p = s.b + dir * (s.r1 * 0.45);
        n = dir;
    }
    else
    {
        uint idx = k - 1u;
        uint ring = idx / 6u;       // 0..3
        uint side = idx % 6u;       // 0..5
        float u = float(ring) / 3.0;
        float angle = float(side) * (TAU / 6.0);
        float3 radDir = t1 * cos(angle) + t2 * sin(angle);
        // Organic bulge profile along the segment (BlobPipe style).
        float midSwell = 1.0 + (s.bulge - 1.0) * sin(u * PI);
        float r = lerp(s.r0, s.r1, u) * midSwell;
        p = lerp(s.a, s.b, u) + radDir * r;
        n = normalize(radDir + dir * ((s.r0 - s.r1) / max(len, 1.0)));
    }
    MeshVertex v = {};
    v.position = p;
    v.normal = n;
    return v;
}

/// Triangle `t` (0..47) of a tapered biomechanical BlobPipe segment.
uint3 segmentTriangle(uint t)
{
    if (t < 6u)
    {
        uint next = (t + 1u) % 6u;
        return uint3(0u, 1u + next, 1u + t);
    }
    if (t < 42u)
    {
        uint st = t - 6u;
        uint strip = st / 12u;
        uint q = (st % 12u) / 2u;
        uint next = (q + 1u) % 6u;
        uint r0 = 1u + strip * 6u;
        uint r1 = r0 + 6u;
        return (st & 1u) == 0u ? uint3(r0 + q, r0 + next, r1 + q) : uint3(r0 + next, r1 + next, r1 + q);
    }
    uint e = t - 42u;
    uint next = (e + 1u) % 6u;
    return uint3(25u, 19u + e, 19u + next);
}

Stored<uint> creaturesMade;                         // the world (`planted`) the mob and shot entities were made for

/// A roaming creature: its slot in `mobs[]`, expanding to `CreatureParts` meshlets.
[Component]
struct Creature
{
    uint slot;
};

/// The material creatures are: chitin, steel, veined armour and glowing cores.
[Tag] struct CreatureMat {};

[System(Init, over: Mobs)]
void makeCreatures(uint k)
{
    if (planted == 0 || creaturesMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, Creature(k));
    world.tag<CreatureBody>(e);
    world.material<CreatureMat>(e);
}

[System(Init)]
void unmakeCreatures(Entity e, Creature c)
{
    if (planted != 0 && creaturesMade != planted)
        world.despawn(e);
}

/// A creature's shape: `CreatureParts` articulated segments (26 corners, 48 triangles each).
[Tag]
struct CreatureBody : IGeometry
{
    static uint meshlets(Entity e) { return CreatureParts; }
    static uint2 counts(Entity e, uint m) { return uint2(26, 48); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        return segmentCorner(creatureSegment(world.get<Creature>(e).slot, m), k);
    }

    static uint3 triangle(Entity e, uint m, uint t) { return segmentTriangle(t); }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        Mob m = mobs[world.get<Creature>(e).slot];
        return m.alive != 0u && inView(m.at, 120, 7000);
    }
};

[MeshDraw(shade: creatureSeen, counts: creatureCounts, copies: mobParts)]
MeshPart creatureDrawn(MeshPart m) => mobParts.drawn(m, clusters, eyeOn(boxSize));
uint2 creatureCounts() => mobParts.counts(clusters);
IdTexels creatureSeen(ItemInput i) => mobParts.seen(i, clusters);

/// Creatures: the G-buffer at the pixels showing them.
[Pixels]
void creatureMat(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<CreatureMat>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<CreatureMat>(clusters);
    if (!p.found)
        return;
    Segment s = creatureSegment(world.get<Creature>(p.entity).slot, p.meshlet);
    float3 n = normalize(p.normal);
    // Procedural chitin / brushed armor noise & normal perturbation.
    float3 q = p.position / 6.0;
    float f = noise.fbm(q, 3);
    float3 bump = float3(noise.perlin(q + 3.1), noise.perlin(q + 17.7), noise.perlin(q + 31.3)) - 0.5;
    n = normalize(n + bump * (s.mat == PartChitin ? 0.55 : s.mat == PartMetal ? 0.25 : 0.15));

    gWorld[t.pixel] = float4(p.position, 1);
    if (s.mat == PartCore)
    {
        gAlbedo[t.pixel] = float4(s.tint, 120);
        gNormal[t.pixel] = float4(n, 2.8);
    }
    else if (s.mat == PartMetal)
    {
        float3 steel = float3(0.20, 0.21, 0.24) * (0.75 + 0.5 * f);
        gAlbedo[t.pixel] = float4(steel, 180);
        gNormal[t.pixel] = float4(n, 0.0);
    }
    else if (s.mat == PartStriped)
    {
        float vein = 1.0 - smoothstep(0.0, 0.08, abs(noise.perlin(p.position / 9.0) - 0.5));
        float3 armour = float3(0.055, 0.05, 0.06) * (0.7 + 0.5 * f);
        gAlbedo[t.pixel] = float4(lerp(armour, s.tint, vein), lerp(110, 60, vein));
        gNormal[t.pixel] = float4(n, vein * 2.4);
    }
    else
    {
        // Dark ribbed biomechanical chitin carapace with subtle specular rim.
        float3 chitin = float3(0.065, 0.058, 0.072) * (0.65 + 0.65 * f);
        gAlbedo[t.pixel] = float4(chitin, 95);
        gNormal[t.pixel] = float4(n, 0.0);
    }
}

// ---- Velocity-aligned energy projectiles (plasma lances, crimson darts, spiked violet orbs) -------------------------

/// A flying shot: its slot in `shots[]`.
[Component]
struct Projectile
{
    uint slot;
};

/// The material energy projectiles are: hot plasma core and tail.
[Tag] struct ShotGlow {};

[System(Init, over: Shots)]
void makeShots(uint k)
{
    if (planted == 0 || creaturesMade == planted)
        return;
    Entity e = world.spawn();
    world.set(e, Projectile(k));
    world.tag<ShotBolt>(e);
    world.material<ShotGlow>(e);
}

[System(Init)]
void unmakeShots(Entity e, Projectile b)
{
    if (planted != 0 && creaturesMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeCreatures(uint i) => creaturesMade = planted;

Segment shotSegment(Shot s)
{
    float3 dir = normalize(s.velocity + float3(0, 0, 1e-4));
    if (s.from == Yours)
        return seg(s.at - dir * 24.0, s.at + dir * 14.0, 0.6, 2.6, 1.5, PartCore, float3(1.0, 0.88, 0.45));
    if (s.from == Orb)
        return seg(s.at - dir * 16.0, s.at + dir * 14.0, 2.0, 7.5, 1.65, PartCore, float3(0.75, 0.32, 1.0));
    return seg(s.at - dir * 22.0, s.at + dir * 12.0, 0.8, 3.8, 1.35, PartCore, float3(1.0, 0.18, 0.26));
}

/// A projectile's shape: one velocity-aligned plasma bolt (26 corners, 48 triangles).
[Tag]
struct ShotBolt : IGeometry
{
    static uint meshlets(Entity e) { return 1; }
    static uint2 counts(Entity e, uint m) { return uint2(26, 48); }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        return segmentCorner(shotSegment(shots[world.get<Projectile>(e).slot]), k);
    }

    static uint3 triangle(Entity e, uint m, uint t) { return segmentTriangle(t); }

    static bool covers(Entity e, uint m, float2 uv) { return true; }

    static bool shows(Entity e)
    {
        Shot s = shots[world.get<Projectile>(e).slot];
        return s.life > 0.0 && inView(s.at, 40, 7000);
    }
};

[MeshDraw(shade: shotSeen, counts: shotCounts, copies: shotBolts)]
MeshPart shotDrawn(MeshPart m) => shotBolts.drawn(m, clusters, eyeOn(boxSize));
uint2 shotCounts() => shotBolts.counts(clusters);
IdTexels shotSeen(ItemInput i) => shotBolts.seen(i, clusters);

/// Energy projectiles: the G-buffer at the pixels showing them.
[Pixels]
void shotGlow(ItemInput i, Canvas canvas)
{
    TilePixel t = tiles.pixel<ShotGlow>(canvas);
    if (!t.inside)
        return;
    VisPoint p = seen().at(t.pixel, eyeOn(canvas.size), t.centred).on<ShotGlow>(clusters);
    if (!p.found)
        return;
    Shot s = shots[world.get<Projectile>(p.entity).slot];
    float3 n = normalize(p.normal);
    float3 dir = normalize(s.velocity + float3(0, 0, 1e-4));
    // Hot white-gold core near the nose, richer coloured plasma along the tail.
    float along = saturate(dot(p.position - s.at, dir) / 24.0 + 0.5);
    float3 col = s.from == Yours ? lerp(float3(1.0, 0.55, 0.12), float3(1.0, 0.96, 0.78), along)
        : s.from == Orb ? lerp(float3(0.45, 0.12, 0.95), float3(0.95, 0.75, 1.0), along)
        : lerp(float3(0.95, 0.08, 0.15), float3(1.0, 0.75, 0.55), along);
    gAlbedo[t.pixel] = float4(col, 160);
    gNormal[t.pixel] = float4(n, 3.2 + along * 2.0);
    gWorld[t.pixel] = float4(p.position, 1);
}
