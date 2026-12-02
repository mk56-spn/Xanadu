// A small deferred renderer for the arena. The hall's boxes and every lamp's bulb are drawn once into a G-buffer
// (albedo, normal, world point); then each 16 x 16 tile lists the lamps that can reach what it shows, and each pixel
// reads the G-buffer once and adds up just those. A pixel pays for the lamps near it, never for all of them: with a
// thousand lamps up that is the whole difference. Open it with: ./run.sh shaders --open=Games/arena
import xanadu;
import ui.input;
import ui.screen;
import ui.rect;

static const uint Torches = 32, PillarLamps = 16, CeilingLamps = 25;
static const uint MostWisps = 960;
static const uint TorchAt = 0;
static const uint PillarAt = TorchAt + Torches;
static const uint CeilingAt = PillarAt + PillarLamps;
static const uint DroneAt = CeilingAt + CeilingLamps;
static const uint ShotAt = DroneAt + Drones;
static const uint FlashAt = ShotAt + Shots;
static const uint WispAt = FlashAt + Flashes;
static const uint Lamps = 1105;       // WispAt + MostWisps, as a number the CPU sizes by
static const uint Each = 4;           // pool pages for one 16 x 16 ball

/// Wandering lamps in the air, on top of the fixed ones, the shots and the blasts (up to 960).
[Default(400)] uniform int wisps;
/// 0 = lit, 1 = albedo, 2 = normals, 3 = light alone, 4 = how many lamps touch each pixel.
[Default(0)] uniform int gbuffer;

struct Lamp
{
    float3 at;
    float radius;           // how far it reaches; 0 is off
    float3 colour;
    float bulb;             // the ball drawn round it; 0 is none
    uint body;              // 1: a drone's hull rather than a glowing bulb
    float3 pad;
};

struct GBuffer
{
    float4 albedo;          // rgb, a = shininess
    float4 normal;          // xyz, w = how much it glows
    float4 world;           // xyz, w = 1 where something was drawn
};

[Size(Lamps)] List<Lamp> lamps;
[Cached] [Size(Each)] Meshes pool;

Image<float4> gAlbedo;
Image<float4> gNormal;
[Precise] Image<float4> gWorld;
Image<float4> lit;

// ---- The lamps --------------------------------------------------------------------------------------------------------

Lamp lamp(float3 at, float radius, float3 colour, float bulb)
{
    Lamp l = { at, radius, colour, bulb, 0, float3(0) };
    return l;
}

Lamp torch(uint k)
{
    uint wall = k / 8, n = k % 8;
    float along = -630 + n * 180;
    float3 at = wall == 0 ? float3(-Inside + 20, -170, along) : wall == 1 ? float3(Inside - 20, -170, along)
        : wall == 2 ? float3(along, -170, -Inside + 20) : float3(along, -170, Inside - 20);
    float flicker = 0.8 + 0.2 * sin(time * 13 + k * 3.1) * sin(time * 7.3 + k);
    return lamp(at, 300, float3(1.0, 0.45, 0.12) * 1.6 * flicker, 7);
}

Lamp pillarLamp(uint k)
{
    float2 centre = float2((k & 4) != 0 ? 420 : -420, (k & 8) != 0 ? 420 : -420);
    float2 side = float2[4](float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1))[k % 4];
    float3 at = float3(centre.x + side.x * 52, -250, centre.y + side.y * 52);
    return lamp(at, 220, float3(0.2, 0.75, 1.0) * 1.3, 5);
}

Lamp ceilingLamp(uint k)
{
    uint row = k / 5;
    float3 at = float3(-560 + (k % 5) * 280, Ceiling + 18, -560 + float(row) * 280);
    return lamp(at, 340, float3(0.55, 0.6, 0.9) * 0.6, 9);
}

Lamp wisp(uint k)
{
    if (k >= uint(wisps))
        return lamp(float3(0), 0, float3(0), 0);
    float3 seed = random3(float2(k, 91));
    float3 speed = 0.05 + random3(float2(k, 17)) * 0.12;
    float3 phase = seed * TAU + time * speed * TAU;
    float3 at = float3(sin(phase.x) * 700, lerp(-40, Ceiling + 40, sin(phase.y) * 0.5 + 0.5), cos(phase.z) * 700);
    float3 colour = colours.oklch(0.75, 0.2, frac(seed.x * 3.7)).rgb;
    return lamp(at, 120 + seed.y * 90, colour * (0.9 + 0.4 * seed.z), 3);
}

[Pass(over: Lamps)]
void lightUp(uint i)
{
    Lamp l = lamp(float3(0), 0, float3(0), 0);
    if (i < PillarAt)
        l = torch(i - TorchAt);
    else if (i < CeilingAt)
        l = pillarLamp(i - PillarAt);
    else if (i < DroneAt)
        l = ceilingLamp(i - CeilingAt);
    else if (i < ShotAt)
    {
        Drone d = drones[i - DroneAt];
        if (d.alive != 0)
        {
            l = lamp(d.at, 240, colours.oklch(0.7, 0.22, frac(d.hue)).rgb * 1.4, 22);
            l.body = 1;
        }
    }
    else if (i < FlashAt)
    {
        Shot s = shots[i - ShotAt];
        if (s.life > 0)
            l = s.mine != 0 ? lamp(s.at, 230, float3(1.0, 0.85, 0.45) * 1.8, 5) : lamp(s.at, 190, float3(1.0, 0.15, 0.25) * 2.0, 8);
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

// ---- The G-buffer: the hall's boxes, then the bulbs ------------------------------------------------------------------

[Pass(128, over: Each * 128)]
void buildBall(uint i) => pool.grid(Sphere(1), pool.page(i, Each), uint2(16));

/// A box a workgroup: six faces of four corners, two triangles each.
[MeshDraw(24, 12, shade: boxLook, copies: Boxes)]
MeshPart hall(MeshPart m)
{
    uint face = min(m.thread, 23) / 4, corner = m.thread % 4;
    uint axis = face / 2;
    bool far = (face & 1) != 0;
    float3 lo = BoxLo[copy], hi = BoxHi[copy];
    float3 n = float3(0);
    n[axis] = far ? 1 : -1;
    float3 p;
    p[axis] = far ? hi[axis] : lo[axis];
    p[(axis + 1) % 3] = (corner & 1) != 0 ? hi[(axis + 1) % 3] : lo[(axis + 1) % 3];
    p[(axis + 2) % 3] = (corner & 2) != 0 ? hi[(axis + 2) % 3] : lo[(axis + 2) % 3];
    m.seen(p, n, eyeOn(boxSize));
    uint t = min(m.thread, 11), first = (t / 2) * 4;
    m.triangle = (t & 1) == 0 ? uint3(first, first + 1, first + 2) : uint3(first + 1, first + 3, first + 2);
    return m;
}

GBuffer boxLook(ItemInput i)
{
    GBuffer g;
    g.albedo = surface(BoxLook[copy], i.world, i.normal);
    g.normal = float4(normalize(i.normal), 0);
    g.world = float4(i.world, 1);
    return g;
}

uint2 ballCounts() => lamps[copy / Each].bulb > 0 ? pool.counts(int(copy % Each)) : uint2(0);

/// Every lamp's bulb: a ball of four pool pages, a page a workgroup.
[MeshDraw(shade: ballLook, counts: ballCounts, copies: Lamps * Each)]
MeshPart bulbs(MeshPart m)
{
    Lamp l = lamps[copy / Each];
    MeshVertex c = {};
    m = pool.part(m, c, int(copy % Each));
    m.seen(l.at + c.position * l.bulb, c.normal, eyeOn(boxSize));
    return m;
}

GBuffer ballLook(ItemInput i)
{
    Lamp l = lamps[copy / Each];
    float3 n = normalize(i.normal);
    GBuffer g;
    g.world = float4(i.world, 1);
    if (l.body != 0)
    {
        // A dark hull with a glowing band round its middle and an eye.
        float band = 1 - smoothstep(0.08, 0.14, abs(n.y));
        float3 toward = normalize(player.at - float3(0, EyeHeight, 0) - l.at);
        float eye = smoothstep(0.93, 0.96, dot(n, toward));
        g.albedo = float4(lerp(float3(0.06, 0.06, 0.07), l.colour, max(band, eye)), 90);
        g.normal = float4(n, max(band, eye) * 3);
        return g;
    }
    g.albedo = float4(l.colour, 8);
    g.normal = float4(n, 1.6);
    return g;
}

// ---- The lights: a tile of 16 x 16 pixels at a time ------------------------------------------------------------------
//
// A tile first finds the box round the world points its pixels show, straight from the G-buffer, then keeps the lamps
// whose reach touches that box: one behind a wall can't reach what the tile sees, so it never makes the list. Then
// each pixel reads the G-buffer once and adds up just the tile's lamps.

static const uint Tile = 16;
static const uint MostListed = 512;

groupshared uint seenLow[3];
groupshared uint seenHigh[3];
groupshared uint listedCount;
groupshared float4 listedAt[MostListed];        // xyz, w = reach
groupshared float3 listedColour[MostListed];

/// A float as a uint that sorts the same way, so atomics can take the smallest and largest.
uint sortable(float f) { uint u = asuint(f); return (u & 0x80000000u) != 0 ? ~u : u | 0x80000000u; }
float unsorted(uint u) => asfloat((u & 0x80000000u) != 0 ? u & 0x7FFFFFFFu : ~u);

[Pixels(16, 16)]
void lightTiles(ItemInput i, Canvas canvas)
{
    bool inside = all(float2(group.pixel) < canvas.size);
    float4 world = inside ? gWorld[group.pixel] : float4(0);
    bool drawn = world.w > 0.5;

    if (group.index < 3)
    {
        seenLow[group.index] = 0xFFFFFFFFu;
        seenHigh[group.index] = 0u;
    }
    if (group.index == 0)
        listedCount = 0;
    GroupMemoryBarrierWithGroupSync();
    if (drawn)
        for (uint a = 0; a < 3; a++)
        {
            InterlockedMin(seenLow[a], sortable(world[a]));
            InterlockedMax(seenHigh[a], sortable(world[a]));
        }
    GroupMemoryBarrierWithGroupSync();

    // Nothing drawn in the tile leaves low above high, and no lamp touches it.
    float3 low = float3(unsorted(seenLow[0]), unsorted(seenLow[1]), unsorted(seenLow[2]));
    float3 high = float3(unsorted(seenHigh[0]), unsorted(seenHigh[1]), unsorted(seenHigh[2]));
    if (seenHigh[0] != 0u)
        for (uint k = group.index; k < Lamps; k += Tile * Tile)
        {
            Lamp l = lamps[k];
            float3 gap = l.at - clamp(l.at, low, high);
            if (l.radius <= 0 || dot(gap, gap) >= l.radius * l.radius)
                continue;
            uint at;
            InterlockedAdd(listedCount, 1u, at);
            if (at < MostListed)
            {
                listedAt[at] = float4(l.at, l.radius);
                listedColour[at] = l.colour;
            }
        }
    GroupMemoryBarrierWithGroupSync();
    if (!inside)
        return;
    uint listed = min(listedCount, MostListed);
    if (gbuffer == 4)
    {
        lit[group.pixel] = float4(float(listed) * 0.02, 0, 0, 1);
        return;
    }
    if (!drawn)
    {
        lit[group.pixel] = float4(0);
        return;
    }

    float4 albedo = gAlbedo[group.pixel];
    float3 n = normalize(gNormal[group.pixel].xyz);
    float3 toEye = normalize(player.at - float3(0, EyeHeight, 0) - world.xyz);
    float3 surfaceColour = gbuffer == 3 ? float3(0.5) : albedo.rgb;
    float shininess = max(albedo.a, 1);
    float3 sum = float3(0);
    for (uint k = 0; k < listed; k++)
    {
        float4 l = listedAt[k];
        float3 toLamp = l.xyz - world.xyz;
        float near = dot(toLamp, toLamp);
        float reach = 1 - near / (l.w * l.w);
        if (reach <= 0)
            continue;
        float3 toward = toLamp * rsqrt(max(near, 1));
        float diffuse = saturate(dot(n, toward));
        float shine = lights.specular(n, toward, toEye, shininess) * diffuse * 0.5;
        sum += (surfaceColour * diffuse + shine) * listedColour[k] * (reach * reach);
    }
    lit[group.pixel] = float4(sum, 1);
}

// ---- The frame: ambient, glow, tone, and the HUD ---------------------------------------------------------------------

[CoversBox]
[Draw(shade: finalLook)]
ItemVertex final(ItemVertex v) => v;

float4 finalLook(ItemInput i)
{
    float4 albedo = gAlbedo[group.pixel];
    float4 normal = gNormal[group.pixel];
    float4 world = gWorld[group.pixel];
    float3 light = lit[group.pixel].rgb;
    if (gbuffer == 1)
        return float4(albedo.rgb, 1);
    if (gbuffer == 2)
        return float4(normal.xyz * 0.5 + 0.5, 1);
    if (gbuffer == 4)
        return float4(colours.oklch(0.25 + light.r * 2.5, 0.15, 0.7 - light.r * 4).rgb, 1);

    float3 rgb = light;
    if (world.w > 0.5)
    {
        float up = saturate(-normal.y * 0.5 + 0.5);
        rgb += albedo.rgb * lerp(0.015, 0.035, up) * (gbuffer == 3 ? 0 : 1);
        rgb += albedo.rgb * normal.w;
    }
    rgb = (rgb * (2.51 * rgb + 0.03)) / (rgb * (2.43 * rgb + 0.59) + 0.14);
    float2 c = i.uv - 0.5;
    rgb *= 1 - 0.5 * dot(c, c);
    rgb = lerp(rgb, float3(0.6, 0.02, 0.02), player.hurt * 0.35 * saturate(length(c) * 2.2));
    return float4(saturate(rgb), 1);
}

static const uint Crosshair = 0, Stats = 1, Badge = 2, Hint = 3;

float2 hudSize(uint part) => part == Crosshair ? float2(40) : part == Stats ? float2(460, 64) : part == Hint ? float2(420, 52) : float2(520, 52);

[Draw(shade: hudLook, blend: mix, copies: 4)]
ItemVertex hud(ItemVertex v)
{
    float s = v.rest.size.y / 1080;
    float2 size = hudSize(copy);
    float2 anchor = copy == Crosshair || copy == Hint ? float2(0) : copy == Stats ? float2(-0.5, 0.5) : float2(-0.5, -0.5);
    float2 from = copy == Crosshair ? float2(0) : copy == Hint ? float2(0, 90) : copy == Stats ? float2(28 + 230, -28 - 32) : float2(28 + 260, 28 + 26);
    float2 middle = v.rest.position + anchor * v.rest.size + from * s;
    v.local = (v.uv - 0.5) * size;
    v.position = middle + v.local * s;
    v.depth = -2000;
    return v;
}

float4 hudLook(ItemInput i)
{
    float2 p = i.local;
    colour c = colours.transparent;
    if (copy == Crosshair)
    {
        float cross = max(Box(float2(16, 2), 1).filled(p, 1), Box(float2(2, 16), 1).filled(p, 1));
        float gap = Circle(4).filled(p, 1);
        c.paint(cross * (1 - gap), colour(1, 1, 1, 0.85));
        return c;
    }
    if (copy == Hint && cursor.captured)
        return c;
    float2 size = hudSize(copy);
    let pill = Box(size, 12).measured(p);
    c.paint(pill.filled(1.2), colour(0.04, 0.05, 0.08, 0.72));
    if (copy == Stats)
    {
        Player pl = player;
        Text health = text("HEALTH ").appended(uint(max(pl.health, 0)));
        c.paint(Label(health, 24).moved(float2(-140, 0)).filled(p), pl.health < 30 ? colours.coral : colours.white);
        c.paint(Label(text("FRAGS ").appended(pl.frags), 24).moved(float2(10, 0)).filled(p), colours.white);
        c.paint(Label(text("DEATHS ").appended(pl.deaths), 24).moved(float2(150, 0)).filled(p), colours.white.withAlpha(0.6));
        return c;
    }
    if (copy == Hint)
    {
        c.paint(Label(text("CLICK TO PLAY"), 24).filled(p), colours.white.withAlpha(0.5 + 0.4 * sin(time * 4)));
        return c;
    }
    Text count = text("").appended(Torches + PillarLamps + CeilingLamps + uint(clamp(wisps, 0, int(MostWisps))));
    c.paint(Label(text("DEFERRED"), 22).moved(float2(-150, 0)).filled(p), colours.gold);
    c.paint(Label(count.appended(text(" LAMPS + SHOTS")), 22).moved(float2(70, 0)).filled(p), colours.white);
    return c;
}

void graph()
{
    play();
    lightUp();
    buildBall();
    hall(gAlbedo, gNormal, gWorld);
    bulbs(gAlbedo, gNormal, gWorld);
    lightTiles();
    final(frame);
    hud(frame);
}
