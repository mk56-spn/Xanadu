// A small deferred renderer for the arena. The map's boxes, the grass, the trees' crowns and every lamp's bulb are
// drawn once into a G-buffer (albedo, normal, world point); then each 16 x 16 tile lists the lamps that can reach what
// it shows, and each pixel reads the G-buffer once and adds up just those. A pixel pays for the lamps near it, never for all of them: with a
// thousand lamps up that is the whole difference. Open it with: ./run.sh shaders --open=Games/arena
import xanadu;
import ui.input;
import ui.screen;
import ui.rect;

static const uint Each = 4;           // pool pages for one 16 x 16 ball

/// 0 = lit, 1 = albedo, 2 = normals, 3 = light alone, 4 = lamps per tile, 5 = AO, 6 = sun stencil shadow.
[Default(0)] uniform int gbuffer;

struct GBuffer
{
    float4 albedo;          // rgb, a = shininess
    float4 normal;          // xyz, w = how much it glows
    float4 world;           // xyz, w = 1 where something was drawn
};

[Cached] [Size(Each)] Meshes pool;

Image<float4> gAlbedo;
Image<float4> gNormal;
[Precise] Image<float4> gWorld;
Image<float4> lit;

// ---- The G-buffer: the hall's boxes, then the bulbs ------------------------------------------------------------------

[Pass(128, over: Each * 128)]
void buildBall(uint i) => pool.grid(Sphere(1), pool.page(i, Each), uint2(16));

/// Every box but the gone ones, the lava's floor (lake), and the 4 flat perimeter walls (sculpted by `walls`).
uint2 boxCounts()
{
    if (copy >= FirstWall && copy < SpawnPads)
        return uint2(0);
    uint look = boxes[copy].look;
    if (look == Gone || look == Magma || look == Sludge)
        return uint2(0);
    return copy < SpawnPads ? uint2(24, 12) : uint2(112, 60);
}

/// Floor/roof as a crisp slab; every interior piece (dais, spawn pads, columns, blocks, cover, ledges, lifts) as a
/// sculpted 4-ring chamfered or octagonal loft.
[MeshDraw(112, 60, shade: boxLook, counts: boxCounts, copies: MostBoxes)]
MeshPart hall(MeshPart m)
{
    Slab box = boxes[copy];
    if (copy < SpawnPads)
    {
        uint face = min(m.thread, 23u) / 4u, corner = m.thread % 4u;
        uint axis = face / 2u;
        bool far = (face & 1u) != 0u;
        float3 lo = box.lo, hi = box.hi;
        float3 n = float3(0);
        n[axis] = far ? 1 : -1;
        float3 p;
        p[axis] = far ? hi[axis] : lo[axis];
        p[(axis + 1u) % 3u] = (corner & 1u) != 0u ? hi[(axis + 1u) % 3u] : lo[(axis + 1u) % 3u];
        p[(axis + 2u) % 3u] = (corner & 2u) != 0u ? hi[(axis + 2u) % 3u] : lo[(axis + 2u) % 3u];
        m.seen(p, n, eyeOn(boxSize));
        uint t = min(m.thread, 11u), first = (t / 2u) * 4u;
        m.triangle = (t & 1u) == 0u ? uint3(first, first + 1u, first + 2u) : uint3(first + 1u, first + 3u, first + 2u);
        return m;
    }
    float3 size = box.hi - box.lo;
    bool tallColumn = size.y > max(size.x, size.z) * 1.45 && (box.look == Pillar || box.look == Bark || box.look == Ice || box.look == Obsidian || box.look == Sandstone);
    uint shape = tallColumn ? ShapeOctagon : (box.look == Lift ? ShapeCorbel : ShapeBox);
    float bevel = tallColumn ? min(size.x, size.z) * 0.29 : (box.look == Dais ? 14.0 : 5.5);
    float yBevel = box.look == Bark ? 2.0 : (size.y <= 20.0 ? 3.5 : 5.0);
    bool smoothRadial = box.look == Bark || (tallColumn && box.look == Pillar);
    return emitLoft(m, box.lo, box.hi, shape, bevel, yBevel, smoothRadial);
}

GBuffer boxLook(ItemInput i)
{
    GBuffer g;
    Slab box = boxes[copy];
    float3 baseN = normalize(i.normal);
    float3 n = surfaceNormal(box.look, i.world, baseN);
    g.albedo = surface(box.look, i.world, baseN);
    g.normal = float4(n, glowOf(box.look, i.world, baseN, box.lo, box.hi));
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
    m.seen(l.at + c.position * l.bulb * l.stretch, normalize(c.normal / l.stretch), eyeOn(boxSize));
    return m;
}

GBuffer ballLook(ItemInput i)
{
    Lamp l = lamps[copy / Each];
    float3 n = normalize(i.normal);
    GBuffer g;
    g.world = float4(i.world, 1);
    if (l.body != 0)
        return hullLook(l, n, i.world, g);
    g.albedo = float4(l.colour, 8);
    g.normal = float4(n, 1.6);
    return g;
}

/// A mob's hull, by kind: dark armour with its own glowing marks and an eye that follows you.
GBuffer hullLook(Lamp l, float3 n, float3 world, GBuffer g)
{
    uint kind = l.body - 1;
    float3 toward = normalize(player.at - float3(0, EyeHeight, 0) - l.at);
    float eye = smoothstep(0.93, 0.96, dot(n, toward));
    float marks = 0;
    switch (kind)
    {
        case Drone:
            marks = 1 - smoothstep(0.08, 0.14, abs(n.y));
            break;
        case Hopper:
            // Stripes over its back.
            marks = step(0.65, frac(atan2(n.z, n.x) / TAU * 10)) * step(n.y, -0.1);
            eye = max(eye, smoothstep(0.9, 0.93, dot(n, normalize(toward + float3(0, -0.4, 0)))));
            break;
        case Turret:
            // Ribs up its sides and a crown.
            marks = max(step(0.85, frac(atan2(n.z, n.x) / TAU * 8)) * 0.6, step(n.y, -0.85));
            break;
        default:
            // Cracks with the core showing through, beating.
            marks = (1 - smoothstep(0.0, 0.08, abs(noise.value(n * 3 + time) - 0.5))) * (0.5 + beats.pulse(0.5, 0.5));
            break;
    }
    float glow = max(marks, eye);
    g.albedo = float4(lerp(float3(0.06, 0.06, 0.07), l.colour, glow), 90);
    g.normal = float4(n, glow * 3);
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
            if (isShadowLight(k))
                continue;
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

