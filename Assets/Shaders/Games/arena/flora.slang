// Stylised foliage: task-amplified meadow grass, branching trees with layered leaf-frond canopies (Meadow) or
// stacked serrated pine-bough tiers (Snow) — zero playdough spheres — and ruffled leafy hedges sprouting sprig cards.

static const uint PatchesAcross = 24;
static const uint Patches = 576;                // PatchesAcross squared, as a number the CPU sizes by
static const float PatchSide = 108;             // 24 x 108 = 2592, covering the entire 2560 x 2560 arena
static const uint BladesEach = 16, BladeCorners = 7, BladeFaces = 5;
static const uint Trunks = 148;                 // MostBoxes - FirstPiece, as a number the CPU sizes by
static const uint TreeBranches = 5;
static const uint CanopyClusters = 16;
static const uint FrondsPerCluster = 8;         // 8 arched leaf paddles x 7 corners = 56 corners, 48 tris
static const uint HedgeSprigs = 14;             // 14 leaf sprigs x 7 corners = 98 corners, 84 tris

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
    float3 n = normalize(lerp(normalize(i.normal), float3(0, -1, 0), 0.65));
    g.albedo = float4(i.colour.rgb, 10);
    g.normal = float4(n, 0);
    g.world = float4(i.world, 1);
    return g;
}

// ---- Sculpted arched leaf-frond helper (7 corners, 6 triangles per frond) -------------------------------------------
// Local frond layout:
//   0: stem base
//   1: left lower wing,  2: right lower wing
//   3: central arched spine (lifted slightly along `up` for 3D crispness)
//   4: left upper wing,  5: right upper wing
//   6: tapered leaf tip (drooping slightly)

void frondCorner(uint c, float3 origin, float3 dir, float3 side, float3 up, float len, float wid, float camber, float droop,
    out float3 p, out float3 n)
{
    float3 baseN = normalize(up - dir * 0.18);
    if (c == 0u)      { p = origin; n = baseN; }
    else if (c == 1u) { p = origin + dir * (len * 0.30) - side * (wid * 0.78) + up * (camber * 0.45); n = normalize(baseN - side * 0.45); }
    else if (c == 2u) { p = origin + dir * (len * 0.30) + side * (wid * 0.78) + up * (camber * 0.45); n = normalize(baseN + side * 0.45); }
    else if (c == 3u) { p = origin + dir * (len * 0.52) + up * camber; n = baseN; }
    else if (c == 4u) { p = origin + dir * (len * 0.74) - side * (wid * 0.58) + up * (camber * 0.35 - droop * 0.25); n = normalize(baseN - side * 0.4 + dir * 0.25); }
    else if (c == 5u) { p = origin + dir * (len * 0.74) + side * (wid * 0.58) + up * (camber * 0.35 - droop * 0.25); n = normalize(baseN + side * 0.4 + dir * 0.25); }
    else              { p = origin + dir * len - up * droop; n = normalize(baseN + dir * 0.5); }
}

uint3 frondTri(uint base, uint j)
{
    static const uint3 Tris[6] = {
        uint3(0, 1, 3), uint3(0, 3, 2),
        uint3(1, 4, 3), uint3(3, 5, 2),
        uint3(4, 6, 3), uint3(3, 6, 5)
    };
    return base + Tris[j];
}

// ---- Tree Branches (5 sculptural boughs per Bark trunk) -------------------------------------------------------------

uint2 branchCounts()
{
    uint b = FirstPiece + copy / TreeBranches;
    return boxes[b].look == Bark ? uint2(26, 48) : uint2(0);
}

[MeshDraw(26, 48, shade: branchLook, counts: branchCounts, copies: Trunks * TreeBranches)]
MeshPart treeBranches(MeshPart m)
{
    uint b = FirstPiece + copy / TreeBranches;
    uint br = copy % TreeBranches;
    Slab trunk = boxes[b];
    float3 top = float3((trunk.lo.x + trunk.hi.x) * 0.5, trunk.lo.y, (trunk.lo.z + trunk.hi.z) * 0.5);
    float tall = trunk.hi.y - trunk.lo.y;
    float3 r = random3(float2(b, br + 11));
    float angle = float(br) * (TAU / float(TreeBranches)) + r.x * 0.65;
    float3 outDir = float3(cos(angle), 0, sin(angle));
    bool pine = biomeNow() == Snow;
    float3 start = top + float3(0, pine ? tall * (0.18 + 0.14 * float(br)) : 12.0 + r.y * 28.0, 0);
    float reach = pine ? 38.0 + float(br) * 8.0 : 54.0 + r.z * 26.0;
    float rise = pine ? 12.0 : -34.0 - r.y * 24.0;
    float sway = sin(time * 1.1 + float(b) * 0.7) * 2.5;
    float3 end = start + outDir * reach + float3(sway, rise, 0);
    Segment s = seg(start, end, pine ? 5.5 : 8.5, pine ? 1.8 : 3.0, 0.92, PartChitin, float3(0.2, 0.13, 0.08));
    return emitSegment(m, s);
}

GBuffer branchLook(ItemInput i)
{
    float3 baseN = normalize(i.normal);
    float3 n = surfaceNormal(Bark, i.world, baseN);
    GBuffer g;
    g.albedo = surface(Bark, i.world, baseN);
    g.normal = float4(n, 0);
    g.world = float4(i.world, 1);
    return g;
}

// ---- Stylised Tree Canopies (16 layered leaf-frond rosettes / serrated pine boughs per tree) ------------------------

uint2 canopyCounts()
{
    uint b = FirstPiece + copy / CanopyClusters;
    return boxes[b].look == Bark ? uint2(56, 48) : uint2(0);
}

[MeshDraw(56, 48, shade: canopyLook, counts: canopyCounts, copies: Trunks * CanopyClusters)]
MeshPart canopy(MeshPart m)
{
    uint b = FirstPiece + copy / CanopyClusters;
    uint cl = copy % CanopyClusters;
    Slab trunk = boxes[b];
    float3 top = float3((trunk.lo.x + trunk.hi.x) * 0.5, trunk.lo.y, (trunk.lo.z + trunk.hi.z) * 0.5);
    float tall = trunk.hi.y - trunk.lo.y;
    bool pine = biomeNow() == Snow;
    float3 r = random3(float2(b, cl + 31));

    float3 centre;
    float clusterScale;
    if (pine)
    {
        // 4 stacked serrated bough tiers narrowing to a crisp spire tip.
        uint tier = cl / 4u;
        uint slot = cl % 4u;
        float tierFrac = float(tier) / 3.0;
        float a = float(slot) * (TAU * 0.25) + float(tier) * 0.45 + r.x * 0.2;
        float rad = lerp(26.0, 4.0, tierFrac);
        float y = trunk.lo.y + tall * lerp(0.58, -0.08, tierFrac);
        float sway = sin(time * 1.1 + float(b) * 0.7) * (1.0 + tierFrac * 3.0);
        centre = float3(top.x + cos(a) * rad + sway, y, top.z + sin(a) * rad);
        clusterScale = lerp(1.15, 0.42, tierFrac);
    }
    else
    {
        // Broad layered stylised canopy tufts clustered round the 5 branches + crown dome.
        float a = float(cl) * 2.39996323 + r.x * 0.4;
        float ring = sqrt((float(cl) + 0.5) / float(CanopyClusters));
        float rad = ring * 74.0;
        float domeY = -58.0 + ring * ring * 44.0 + (r.y - 0.5) * 22.0;
        float sway = sin(time * 1.3 + float(b) * 0.7 + float(cl) * 0.4) * 3.5;
        centre = top + float3(cos(a) * rad + sway, domeY, sin(a) * rad);
        clusterScale = (0.78 + 0.45 * r.z) * lerp(1.15, 0.85, ring);
    }

    uint k = min(m.thread, 55u);
    uint frond = k / 7u;
    uint c = k % 7u;
    float3 fr = random3(float2(b * 32u + cl, frond + 7u));
    float fa = float(frond) * (TAU / float(FrondsPerCluster)) + fr.x * 0.45;
    float tilt = pine ? (0.35 + fr.y * 0.25) : (-0.35 + fr.y * 0.75);
    float3 dir = normalize(float3(cos(fa), tilt, sin(fa)));
    float3 side = normalize(cross(float3(0, -1, 0), dir) + float3(1e-4, 0, 0));
    float3 up = cross(dir, side);
    if (up.y > 0) up = -up;

    float len = (pine ? 48.0 : 42.0) * clusterScale * (0.82 + 0.36 * fr.z);
    float wid = (pine ? 17.0 : 24.0) * clusterScale * (0.85 + 0.30 * fr.x);
    float camber = (pine ? 4.0 : 9.0) * clusterScale;
    float droop = (pine ? 14.0 : 6.0) * clusterScale;
    float flutter = sin(time * 2.6 + float(b) + float(cl) * 0.7 + float(frond)) * 2.2;

    float3 p, n;
    frondCorner(c, centre, dir, side, up, len, wid, camber, droop + flutter * (c == 6u ? 1.0 : 0.3), p, n);
    m.seen(p, n, eyeOn(boxSize));

    // Per-corner sunlit tip & shaded interior gradient baked cleanly into vertex colour.
    float tipGrad = c == 0u ? 0.55 : (c == 3u ? 0.88 : (c == 6u ? 1.28 : 1.0));
    float3 treeRand = random3(float2(b, 77));
    float3 leafCol;
    if (pine)
    {
        float snowCap = smoothstep(-0.15, -0.65, n.y) * (0.55 + 0.45 * fr.y);
        float3 evergreen = lerp(float3(0.025, 0.11, 0.065), float3(0.06, 0.22, 0.12), fr.z);
        leafCol = lerp(evergreen * tipGrad, float3(0.86, 0.90, 0.96), snowCap);
    }
    else
    {
        float3 base = treeRand.z > 0.82
            ? colours.oklch(0.62, 0.16, 0.09 + treeRand.x * 0.08).rgb
            : colours.oklch(0.50 + treeRand.y * 0.10, 0.15, 0.36 + (treeRand.x - 0.5) * 0.11).rgb;
        float3 tipTint = treeRand.z > 0.82 ? float3(1.0, 0.78, 0.28) : float3(0.42, 0.72, 0.16);
        leafCol = lerp(base * 0.58, lerp(base, tipTint, 0.45), saturate((tipGrad - 0.55) * 1.35));
    }
    m.corner.colour = float4(leafCol, 1.0);

    uint t = min(m.thread, 47u);
    m.triangle = frondTri((t / 6u) * 7u, t % 6u);
    return m;
}

GBuffer canopyLook(ItemInput i)
{
    float3 n = normalize(i.normal);
    // Crisp stylised leaf-vein & serrated edge micro-relief.
    float vein = noise.perlin(i.world / 7.5);
    float3 tip = float3(noise.perlin(i.world / 9.0), noise.perlin(i.world / 9.0 + 13.7), noise.perlin(i.world / 9.0 + 29.1)) - 0.5;
    n = normalize(n + tip * 0.55);
    GBuffer g;
    g.albedo = float4(i.colour.rgb * (0.86 + 0.28 * vein), 14);
    g.normal = float4(n, 0);
    g.world = float4(i.world, 1);
    return g;
}

// ---- Stylised Leafy Hedges (task-amplified ruffled leaf sprigs blanketing every Hedge box) --------------------------

uint hedgeGrows()
{
    if (biomeNow() != Meadow)
        return 0;
    Slab box = boxes[FirstPiece + copy];
    if (box.look != Hedge)
        return 0;
    float3 mid = (box.lo + box.hi) * 0.5;
    Eye eye = eyeOn(float2(1920, 1080));
    float3 v = eye.viewed(mid);
    float reach = length(box.hi - box.lo) * 0.6;
    if (v.z < -reach || abs(v.x) > v.z * 1.35 + reach * 1.5 || abs(v.y) > v.z * 0.85 + reach * 1.5)
        return 0;
    return v.z < 650.0 ? 8u : 4u;
}

[MeshDraw(98, 84, shade: canopyLook, task: hedgeGrows, copies: Trunks)]
MeshPart hedgeLeaves(MeshPart m)
{
    Slab box = boxes[FirstPiece + copy];
    uint k = min(m.thread, 97u);
    uint sprig = k / 7u;
    uint c = k % 7u;
    uint3 seed = uint3(copy + 100u, launch, sprig);
    float3 r = float3(random(seed), random(seed + 19u), random(seed + 47u));

    // Place sprig on top face (35%) or one of the 4 vertical sides (65%) so the box silhouette breaks up completely.
    float3 origin, outN;
    if (r.z < 0.36)
    {
        origin = float3(lerp(box.lo.x, box.hi.x, r.x), box.lo.y + 3.0, lerp(box.lo.z, box.hi.z, r.y));
        outN = float3(0, -1, 0);
    }
    else
    {
        uint sideIdx = uint(frac(r.z * 7.13) * 4.0);
        float y = lerp(box.lo.y + 4.0, box.hi.y - 6.0, r.y);
        if (sideIdx == 0u)      { origin = float3(box.lo.x + 2.0, y, lerp(box.lo.z, box.hi.z, r.x)); outN = float3(-1, 0, 0); }
        else if (sideIdx == 1u) { origin = float3(box.hi.x - 2.0, y, lerp(box.lo.z, box.hi.z, r.x)); outN = float3(1, 0, 0); }
        else if (sideIdx == 2u) { origin = float3(lerp(box.lo.x, box.hi.x, r.x), y, box.lo.z + 2.0); outN = float3(0, 0, -1); }
        else                    { origin = float3(lerp(box.lo.x, box.hi.x, r.x), y, box.hi.z - 2.0); outN = float3(0, 0, 1); }
    }

    float a = random(seed + 83u) * TAU;
    float3 jitter = float3(cos(a) * 0.55, -0.35 + (r.x - 0.5) * 0.4, sin(a) * 0.55);
    float3 dir = normalize(outN + jitter);
    float3 side = normalize(cross(float3(0, -1, 0), dir) + float3(0.01, 0, 0));
    float3 up = cross(dir, side);
    if (up.y > 0) up = -up;

    float len = 16.0 + 14.0 * random(seed + 101u);
    float wid = 10.0 + 7.0 * random(seed + 131u);
    float flutter = sin(time * 2.4 + origin.x * 0.04 + origin.z * 0.04) * 1.6;
    float3 p, n;
    frondCorner(c, origin, dir, side, up, len, wid, 4.0, 3.0 + flutter, p, n);
    m.seen(p, n, eyeOn(boxSize));

    float tipGrad = c == 0u ? 0.5 : (c == 6u ? 1.3 : 0.95);
    float blossom = step(0.955, random(seed + 173u)) * step(2.5, float(c));
    float3 leaf = lerp(float3(0.04, 0.18, 0.05), float3(0.24, 0.52, 0.11), r.y) * tipGrad;
    float3 petal = colours.oklch(0.84, 0.16, random(seed + 211u)).rgb;
    m.corner.colour = float4(lerp(leaf, petal, blossom), 1.0);

    uint t = min(m.thread, 83u);
    m.triangle = frondTri((t / 6u) * 7u, t % 6u);
    return m;
}
