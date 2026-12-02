// What grows: the meadow's grass and the crowns of the trees, drawn straight into the G-buffer.
//
// Grass is never stored. The floor is 24 x 24 patches, a copy each; the task stage drops the patches out of view or
// under a box, and launches more workgroups the nearer a patch is. Each workgroup grows 16 blades where a hash puts
// them, coloured by the field's drifts of grass (meadowTint) and bent by the wind.
//
// A tree is a trunk box (look Bark) and a crown of four balls from the bulbs' pool round its top: broad, uneven
// crowns in the meadow, stacked tiers dusted with snow on the pines.

static const uint PatchesAcross = 24;
static const uint Patches = 576;                // PatchesAcross squared, as a number the CPU sizes by
static const float PatchSide = 64;
static const uint BladesEach = 16, BladeCorners = 7, BladeFaces = 5;
static const uint CrownBalls = 4;
static const uint Trunks = 84;                  // MostBoxes - FirstPiece, as a number the CPU sizes by

/// Mesh workgroups of blades a patch right by you grows (fewer further off).
[Default(8)] uniform int grassDensity;

float3 patchMiddle(uint p)
{
    float2 cell = (float2(p % PatchesAcross, p / PatchesAcross) - PatchesAcross * 0.5 + 0.5) * PatchSide;
    return float3(cell.x, 0, cell.y);
}

/// How many workgroups patch `copy` launches: none outside the meadow, under a box or out of view.
uint grows()
{
    if (biomeNow() != Meadow)
        return 0;
    float3 middle = patchMiddle(copy);
    if (solid(middle - float3(0, 1, 0)))
        return 0;
    Eye eye = eyeOn(float2(1920, 1080));
    float3 v = eye.viewed(middle - float3(0, 12, 0));
    float reach = PatchSide;
    if (v.z < -reach || abs(v.x) > v.z * 1.3 + reach * 1.5 || abs(v.y) > v.z * 0.8 + reach * 1.5)
        return 0;
    float near = saturate(1 - length(v) / 1100);
    return clamp(uint(ceil(near * near * float(grassDensity))), 1u, 32u);
}

[MeshDraw(112, 80, shade: grassLook, task: grows, copies: Patches)]
MeshPart blades(MeshPart m)
{
    uint k = min(m.thread, BladesEach * BladeCorners - 1), b = k / BladeCorners, c = k % BladeCorners;
    uint3 seed = uint3(copy, launch, b);
    float3 root = patchMiddle(copy) + float3(random(seed) - 0.5, 0, random(seed + 7u) - 0.5) * PatchSide;
    float tall = random(seed + 13u);
    float height = 9 + 16 * tall + step(0.93, tall) * 14;
    float facing = random(seed + 29u) * TAU;
    float up = float(c / 2) / 3.0;
    float side = c == 6 ? 0.0 : (c % 2 == 0 ? -1.0 : 1.0) * 2.4 * (1.0 - up);
    float gust = sin(time * 1.7 + root.x * 0.01 + root.z * 0.013) * 0.5 + 0.5;
    float lean = (0.3 + 0.7 * gust) * up * up;
    float3 across = float3(cos(facing), 0, sin(facing));
    float3 p = root + across * side + float3(0.45, 0.25, 0.2) * lean * height - float3(0, height * up, 0);
    float3 n = normalize(float3(-across.z, -0.3, across.x));
    m.seen(p, n, eyeOn(boxSize));
    float3 tint = meadowTint(root.xz) * (0.8 + 0.4 * random(seed + 41u));
    m.corner.colour = float4(tint * lerp(0.45, 1.25, up), 1);
    uint t = min(m.thread, BladesEach * BladeFaces - 1), blade = t / BladeFaces, j = t % BladeFaces, base = blade * BladeCorners;
    m.triangle = base + (j % 2 == 0 ? uint3(j, j + 1, j + 2) : uint3(j, j + 2, j + 1));
    return m;
}

GBuffer grassLook(ItemInput i)
{
    GBuffer g;
    // Lit mostly as the ground it covers, so the field reads soft rather than as a thousand cards.
    float3 n = normalize(lerp(normalize(i.normal), float3(0, -1, 0), 0.65));
    g.albedo = float4(i.colour.rgb, 10);
    g.normal = float4(n, 0);
    g.world = float4(i.world, 1);
    return g;
}

// ---- Trees ----------------------------------------------------------------------------------------------------------

/// Ball `ball` of the crown on trunk box `b`: its middle and radius, and its squash (y over x and z). 0 radius: none.
float4 crownBall(Slab trunk, uint b, uint ball, out float squash)
{
    squash = 1;
    if (trunk.look != Bark)
        return float4(0);
    float3 base = float3((trunk.lo.x + trunk.hi.x) * 0.5, trunk.lo.y, (trunk.lo.z + trunk.hi.z) * 0.5);
    float tall = trunk.hi.y - trunk.lo.y;
    float3 r = random3(float2(b, ball));
    float sway = sin(time * 1.1 + b * 0.7) * 2 * float(ball + 1);
    if (biomeNow() == Snow)
    {
        // A pine: tiers narrowing to the top.
        squash = 0.55;
        float y = trunk.lo.y + tall * 0.55 - float(ball) * tall * 0.2;
        return float4(base.x + sway, y, base.z, 66 - float(ball) * 15);
    }
    if (ball == 0)
        return float4(base + float3(sway, -20, 0), 72 + r.x * 26);
    float a = (float(ball) + r.y) * TAU / 3;
    return float4(base + float3(cos(a) * 46 + sway, 10 - r.z * 50, sin(a) * 46), 46 + r.x * 22);
}

uint2 crownCounts()
{
    uint b = FirstPiece + copy / (CrownBalls * Each);
    return boxes[b].look == Bark ? pool.counts(int(copy % Each)) : uint2(0);
}

[MeshDraw(shade: leafLook, counts: crownCounts, copies: Trunks * CrownBalls * Each)]
MeshPart crowns(MeshPart m)
{
    uint b = FirstPiece + copy / (CrownBalls * Each);
    float squash;
    float4 ball = crownBall(boxes[b], b, (copy / Each) % CrownBalls, squash);
    MeshVertex c = {};
    m = pool.part(m, c, int(copy % Each));
    float3 stretch = float3(1, squash, 1);
    m.seen(ball.xyz + c.position * ball.w * stretch, normalize(c.normal / stretch), eyeOn(boxSize));
    return m;
}

GBuffer leafLook(ItemInput i)
{
    uint b = FirstPiece + copy / (CrownBalls * Each);
    float3 n = normalize(i.normal);
    // Clumps of leaves: the normal tipped by lumpy noise, darker where the crown faces down.
    float3 q = i.world / 11;
    float3 tip = float3(noise.value(q), noise.value(q + 17.3), noise.value(q + 41.9)) - 0.5;
    n = normalize(n + tip * 1.4);
    float clump = noise.value(i.world / 26);
    float3 r = random3(float2(b, 77));
    float3 green;
    if (biomeNow() == Snow)
    {
        green = lerp(float3(0.02, 0.09, 0.05), float3(0.05, 0.18, 0.09), clump);
        float snow = smoothstep(-0.2, -0.55, n.y + (clump - 0.5) * 0.6);
        green = lerp(green, float3(0.8, 0.85, 0.92), snow);
    }
    else
    {
        // Mostly greens of their own, now and then one turning.
        float3 leaf = colours.oklch(0.48 + r.y * 0.12, 0.13, 0.36 + (r.x - 0.5) * 0.12).rgb;
        if (r.z > 0.84)
            leaf = colours.oklch(0.6, 0.15, 0.1 + r.x * 0.08).rgb;
        green = leaf * (0.55 + 0.6 * clump);
    }
    green *= lerp(0.55, 1, saturate(-normalize(i.normal).y * 0.5 + 0.5));
    GBuffer g;
    g.albedo = float4(green, 8);
    g.normal = float4(n, 0);
    g.world = float4(i.world, 1);
    return g;
}
