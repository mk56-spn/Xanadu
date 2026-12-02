// The trees: at most one in each 64-unit cell of the world, so any point finds the trees round it by its cell alone
// (to bump into a trunk, or to ask what shades it from the sun). Rows of poplars along the cart tracks, oak and birch
// woods in the folds of the hills, a fringe along the river and pines taking over as the land climbs, none above the
// tree line, on the steep, on a road, a field, a yard or anything built. Each tree draws one of the grown forms in
// treeforms.slang (trunk, branches, twigs) with cards of cut-out leaves on its twigs: many small ones close by, fewer
// and bigger far off, so the outline is always ragged leaves and never a smooth lump.

static const uint TreeSide = 256;
static const float TreeCell = 64;
static const uint MostTrees = 65536;               // TreeSide squared
static const uint OakTree = 0, PoplarTree = 1, PineTree = 2, BirchTree = 3, BushTree = 4;
static const uint CardsPerLaunch = 16;

struct Tree
{
    float2 at;
    float alt;              // the ground at its foot
    float tall;             // 0: no tree in this cell
    float crown;            // the crown's widest reach
    uint kind;
    uint seed;
    float trunk;            // the trunk's radius
};

[Cached] [Size(MostTrees)] List<Tree> trees;

int2 treeCellOf(float2 xz) => clamp(int2(floor((xz + WorldHalf) / TreeCell)), int2(0), int2(TreeSide - 1));
uint treeIndex(int2 c) => uint(c.y) * TreeSide + uint(c.x);

/// The crown's middle (in the world, y down) and its reach across (x) and up (y).
float3 crownMiddle(Tree t)
{
    float f = t.tall > 500 ? 0.7 : t.kind == BushTree ? 0.5 : t.kind == PineTree ? 0.58 : t.kind == PoplarTree ? 0.56 : t.kind == BirchTree ? 0.64 : 0.62;
    return float3(t.at.x, -(t.alt + t.tall * f), t.at.y);
}

float2 crownRadii(Tree t)
{
    float f = t.tall > 500 ? 0.27 : t.kind == BushTree ? 0.5 : t.kind == PineTree ? 0.42 : t.kind == PoplarTree ? 0.44 : t.kind == BirchTree ? 0.36 : 0.38;
    return float2(t.crown, t.tall * f);
}

/// How far the crown reaches across at `v` (-1 its bottom, 1 its top), as a share of its widest.
float crownProfile(uint kind, float v)
{
    float u = saturate(1 - v * v);
    if (kind == PineTree)
        return saturate((1 - v) * 0.5) * smoothstep(-1.05, -0.75, v);
    if (kind == PoplarTree)
        return pow(u, 0.6) * (1 - 0.35 * saturate(v));
    return sqrt(u);
}

/// Where trunks stop and crowns take over.
float trunkTop(Tree t) => -crownMiddle(t).y - crownRadii(t).y * (t.kind == PineTree ? 0.9 : 0.4);

// ---- Planting ----------------------------------------------------------------------------------------------------------

Tree noTree()
{
    Tree t = {};
    return t;
}

[Pass(256, over: MostTrees)]
void plantTrees(uint i)
{
    int2 c = int2(i % TreeSide, i / TreeSide);
    float2 corner = float2(c) * TreeCell - WorldHalf;
    float3 r = random3(float2(i, 3.7));
    float2 xz = corner + (0.15 + 0.7 * r.xy) * TreeCell;
    Tree t = noTree();
    t.seed = i;
    Plan p = plan;

    // The great oak, alone on its rise: four times any other.
    Place oak = sites[Oak];
    if (all(treeCellOf(oak.at) == c))
    {
        t.kind = OakTree;
        t.at = oak.at;
        t.tall = 640;
        t.crown = 330;
        t.trunk = 30;
        t.alt = oak.alt - 6;
        trees[i] = t;
        return;
    }

    // Poplars line cardHalf the cart tracks, one each side every cell or so; no tree stands on any road.
    bool poplar = false;
    for (uint k = 0; k < p.roads; k++)
    {
        Road rd = roads[k];
        if (rd.kind == Span)
            continue;
        float f = along(xz, rd.a, rd.b);
        float2 near = lerp(rd.a, rd.b, f);
        float d = distance(xz, near);
        if (d > rd.width * 0.5 + 60)
            continue;
        if (rd.kind == Track && random(float2(k, 5.1)) < 0.6 && f > 0.04 && f < 0.96)
        {
            float2 way = normalize(rd.b - rd.a);
            float2 side = float2(-way.y, way.x) * (dot(xz - near, float2(-way.y, way.x)) < 0 ? -1 : 1);
            float2 spot = near + side * (rd.width * 0.5 + 30);
            if (all(treeCellOf(spot) == c))
            {
                xz = spot;
                poplar = true;
                break;
            }
        }
        trees[i] = t;
        return;
    }

    float4 m = marksAt(xz);
    if (max(max(m.r, m.g), max(m.b, m.a)) > 0.04)
    {
        trees[i] = t;
        return;
    }
    float alt = altitudeAt(xz);
    float flat = -groundNormal(xz, 10).y;
    float bank = fromRiver(xz);
    if (flat < 0.8 || bank < 70 || alt > 2350)
    {
        trees[i] = t;
        return;
    }
    for (uint k = 0; k < Sites; k++)
    {
        Place s = sites[k];
        if (distance(xz, s.at) < (k == Town ? 1050 : s.radius + 90) )
        {
            trees[i] = t;
            return;
        }
    }
    if (inChurchyard(xz, 60))
    {
        trees[i] = t;
        return;
    }
    for (uint k = 0; k < p.houses; k++)
        if (all(abs(xz - houses[k].at) < houses[k].extent + 70))
        {
            trees[i] = t;
            return;
        }

    if (nearLookout(xz, 340))
    {
        trees[i] = t;
        return;
    }
    float roll = random(float2(i, 11.3));
    float size = random(float2(i, 19.1));
    if (poplar)
    {
        t.kind = PoplarTree;
        t.tall = 250 + size * 110;
        t.crown = 34 + size * 12;
        t.trunk = 7;
    }
    else
    {
        float woods = smoothstep(0.5, 0.66, noise.fbm(xz / 2600 + rolled(3, 1) * 40, 4));
        float fringe = 1 - smoothstep(90, 340, bank);
        float chance = 0.025 + woods * 0.78 + fringe * 0.35;
        // Hedgerows along the fields' edges, and scrub dotted over the meadows and the woods' margins.
        bool hedge = false;
        for (uint k = 0; k < p.fields; k++)
        {
            float d = outside(xz, fields[k].lo, fields[k].hi);
            hedge = hedge || (d > 10 && d < 44);
        }
        float scrub = hedge ? 0.85 : 0.05 + smoothstep(0.38, 0.5, noise.fbm(xz / 2600 + rolled(3, 1) * 40, 4)) * 0.25 + fringe * 0.15;
        if (r.z > chance)
        {
            if (random(float2(i, 23.3)) > scrub || alt > 2000)
            {
                trees[i] = t;
                return;
            }
            t.kind = BushTree;
            t.tall = 44 + size * 40;
            t.crown = 30 + size * 22 + (hedge ? 10 : 0);
            t.trunk = 3;
            t.at = xz;
            t.alt = altitudeAt(xz) - 8;
            trees[i] = t;
            return;
        }
        float pines = smoothstep(1050, 1650, alt + (noise.perlin(xz / 700) - 0.5) * 500);
        if (roll < pines)
        {
            t.kind = PineTree;
            t.tall = 230 + size * 170;
            t.crown = t.tall * (0.26 + 0.06 * r.x);
            t.trunk = 7 + size * 3;
        }
        else if (roll < pines + 0.2 * (1 - pines))
        {
            t.kind = BirchTree;
            t.tall = 190 + size * 70;
            t.crown = 48 + size * 20;
            t.trunk = 5;
        }
        else
        {
            t.kind = OakTree;
            t.tall = 170 + size * 100;
            t.crown = 72 + size * 50 + woods * 10;
            t.trunk = 9 + size * 4;
        }
    }
    t.at = xz;
    t.alt = min(min(altitudeAt(xz + float2(t.trunk, 0)), altitudeAt(xz - float2(t.trunk, 0))),
        min(altitudeAt(xz + float2(0, t.trunk)), altitudeAt(xz - float2(0, t.trunk)))) - 2;
    trees[i] = t;
}

// ---- Bumping into them, and their shade ------------------------------------------------------------------------------

/// Whether the box lo..hi touches any trunk.
bool treeOverlaps(float3 lo, float3 hi)
{
    int2 a = treeCellOf(lo.xz - 16), b = treeCellOf(hi.xz + 16);
    for (int z = a.y; z <= b.y; z++)
        for (int x = a.x; x <= b.x; x++)
        {
            Tree t = trees[treeIndex(int2(x, z))];
            if (t.tall <= 0)
                continue;
            float w = t.kind == BushTree ? t.crown * 0.5 : t.trunk * 0.9;
            float3 tlo = float3(t.at.x - w, -trunkTop(t), t.at.y - w), thi = float3(t.at.x + w, -t.alt, t.at.y + w);
            if (all(lo < thi) && all(hi > tlo))
                return true;
        }
    return false;
}

/// How much light the crowns let through to `p` from along `way`: the leaves thin it, never quite black it.
float treeShade(float3 p, float3 way)
{
    float open = 1;
    for (uint k = 0; k < 14; k++)
    {
        float3 q = p + way * (14 + float(k) * 34);
        if (-q.y - bakedAt(q.xz) > 430)
            break;
        int2 base = treeCellOf(q.xz - TreeCell);
        for (uint n = 0; n < 9; n++)
        {
            Tree t = trees[treeIndex(min(base + int2(n % 3, n / 3), int2(TreeSide - 1)))];
            if (t.tall <= 0)
                continue;
            float3 mid = crownMiddle(t);
            float2 radii = crownRadii(t);
            float v = (mid.y - q.y) / radii.y;
            if (abs(v) >= 1)
                continue;
            float across = distance(q.xz, mid.xz) / max(radii.x * crownProfile(t.kind, v), 1);
            open *= 1 - 0.42 * smoothstep(1.0, 0.55, across);
        }
        if (open < 0.05)
            break;
    }
    return open;
}

// ---- Drawing ---------------------------------------------------------------------------------------------------------
// A tree draws its form (treeforms.slang) turned by its seed and stretched to fill its crown: a dark core so far
// crowns stay full, the trunk, its branches, its twigs four to a launch, then cards of cut-out leaves on the twigs'
// leaf clusters. Further off the twigs and then the branches drop out, and fewer, bigger cards cover the same clusters.

/// How many launches of sixteen leaf cards tree `copy` draws this frame: at least one however far, more close by.
uint treeClusters(Tree t, float far) => t.tall > 500 ? (far < 3000 ? 16u : 8u) : t.kind == BushTree ? (far < 500 ? 4u : far < 1200 ? 2u : 1u)
    : far < 700 ? 10u : far < 1400 ? 6u : far < 2600 ? 3u : 2u;

/// How much fuller the leaves grow with distance (0 close, 1 far), so far crowns read solid instead of see-through.
float leafFullness(float far) => saturate((far - 500) / 2500);

/// How big one leaf is on the cards, growing with distance so far trees don't fizz.
float leafSize(Tree t, float far) => max(t.kind == PineTree ? 9.0 : 11.0, far * 0.011) * (t.tall > 500 ? 1.4 : 1.0);

uint formOf(Tree t) => t.tall > 500 ? GiantForm : t.kind * FormVariants + t.seed % FormVariants;

/// How many of its form's branches and launches of twigs a tree draws from `far` away.
uint shownBranches(Tree t, float far) => far < 2400 || t.tall > 500 ? forms[formOf(t)].branches : 0u;
uint shownTwigLaunches(Tree t, float far) => far < 1000 || (t.tall > 500 && far < 3000) ? (forms[formOf(t)].twigs + 3) / 4 : 0u;

Stored<uint> treesMade;                             // the world (`planted`) the tree entities were made for

/// A planted tree or bush: its cell in `trees[]`.
[Component]
struct PlantedTree
{
    uint cell;
};

/// The material trees and bushes are: furrowed bark, crown core, and alpha-masked leaf clusters.
[Tag] struct TreeFoliage {};

[System(Init, over: MostTrees)]
void makeTrees(uint i)
{
    if (planted == 0 || treesMade == planted)
        return;
    if (trees[i].tall <= 0)
        return;
    Entity e = world.spawn();
    world.set(e, PlantedTree(i));
    world.tag<TreeMesh>(e);
    world.material<TreeFoliage>(e);
}

[System(Init)]
void unmakeTrees(Entity e, PlantedTree t)
{
    if (planted != 0 && treesMade != planted)
        world.despawn(e);
}

[System(Init, 1, over: 1)]
void madeTrees(uint i) => treesMade = planted;

/// How many leaf cells across one card of tree `t` at distance `far`.
float leafGrid(Tree t, float far)
{
    uint form = formOf(t);
    TreeForm shape = forms[form];
    float2 radii = crownRadii(t);
    uint cards = treeClusters(t, far) * CardsPerLaunch;
    uint spots = max(shape.leaves, 1u);
    float stretch = 0.5 * (t.crown / shape.reach + t.tall / shape.height);
    float avgHalf = clamp(shape.reach * 0.22 * stretch * 0.7 * sqrt(max(float(spots) / float(cards), 1.0)), 6.0, max(radii.x * 0.8, 8.0));
    return max(2.0 * avgHalf / leafSize(t, far), 1.5);
}

/// A point in form space onto tree `t` in the world: turned by its seed, stretched to its height and crown.
float3 placed(Tree t, float3 f)
{
    TreeForm form = forms[formOf(t)];
    float a = float(t.seed % 360) * 0.01745;
    float2 xz = rotate(f.xz, a) * (t.crown / form.reach);
    return float3(t.at.x + xz.x, -(t.alt + f.y * (t.tall / form.height)), t.at.y + xz.y);
}

/// A gentle sway in the wind, more the higher up the tree.
float3 swayed(Tree t, float3 p)
{
    float up = saturate((-p.y - t.alt) / t.tall);
    float give = t.kind == PoplarTree ? 7 : t.kind == BushTree ? 1 : 3.5;
    float gust = sin(time * 0.9 + float(t.seed) * 0.37) + 0.4 * sin(time * 2.3 + float(t.seed));
    return p + float3(gust, 0, gust * 0.6) * give * up * up;
}

float3 leafTint(Tree t)
{
    float3 r = random3(float2(t.seed, 77));
    float3 c = t.kind == BushTree ? lerp(float3(0.1, 0.14, 0.05), float3(0.2, 0.22, 0.08), r.x)
        : t.kind == PineTree ? lerp(float3(0.045, 0.085, 0.055), float3(0.075, 0.13, 0.075), r.x)
        : t.kind == PoplarTree ? lerp(float3(0.12, 0.17, 0.06), float3(0.19, 0.24, 0.08), r.x)
        : t.kind == BirchTree ? lerp(float3(0.24, 0.29, 0.09), float3(0.33, 0.34, 0.12), r.x)
        : lerp(float3(0.13, 0.18, 0.06), float3(0.23, 0.26, 0.09), r.x);
    // Now and then one already turning.
    if (t.kind != PineTree && r.y > 0.9)
        c = lerp(c, float3(0.42, 0.3, 0.09), 0.5 + 0.4 * r.z);
    return c;
}

/// Corner `k` of a stem drawn as `rings` rings of `sides` + 1 corners (the seam doubled so the bark wraps), its rings
/// on the curve's points `pick` apart. Bark coordinates ride on uv: round the stem and along it, in world units.
MeshVertex stemVertex(Tree t, Stem s, uint k, uint rings, uint sides, uint pick, bool trunk)
{
    uint ring = min(k / (sides + 1), rings - 1), side = k % (sides + 1);
    uint at = ring * pick, before = at == 0 ? 0 : at - pick, after = min(at + pick, 4u);
    float3 p = placed(t, stemPoint(s, at).xyz);
    float3 way = unitOr(placed(t, stemPoint(s, after).xyz) - placed(t, stemPoint(s, before).xyz), float3(0, -1, 0));
    float3 ref = across(unitOr(placed(t, s.p4.xyz) - placed(t, s.p0.xyz), way));
    float3 sd = unitOr(ref - way * dot(ref, way), across(way)), ot = cross(way, sd);
    float r = max(stemPoint(s, at).w * t.trunk, 0.4);
    float ang = float(side) / float(sides) * TAU;
    if (trunk && ring == 0)
    {
        // Buttressed roots splayed at the foot, sunk well in so a slope never shows under it.
        r *= 1.7 + 0.8 * random(float2(t.seed, side % sides + 40));
        p.y += 16;
    }
    else if (trunk && ring == 1)
        r *= 1.15;
    else
        r *= 0.9 + 0.2 * random(float2(t.seed * 8 + side % sides, ring));
    float3 n = sd * cos(ang) + ot * sin(ang);
    float along = 0;
    for (uint j = 0; j < at; j++)
        along += distance(stemPoint(s, j).xyz, stemPoint(s, j + 1).xyz);
    float3 at3 = swayed(t, p + n * r);
    if (any(isnan(at3)) || any(isinf(at3)))
        at3 = float3(t.at.x, -t.alt, t.at.y);
    MeshVertex v = {};
    v.position = at3;
    v.normal = n;
    v.u = float(side) / float(sides) * TAU * r;
    v.v = along * t.tall / forms[formOf(t)].height;
    return v;
}

/// `v` made a unit long, or `or` when it has no length to speak of.
float3 unitOr(float3 v, float3 or) => dot(v, v) > 1e-8 ? normalize(v) : or;

/// Triangle `j` of a stem's tube, its corners from `first`.
uint3 stemTriangle(uint j, uint first, uint sides)
{
    uint seg = j / (sides * 2), h = j % (sides * 2), q = h / 2;
    uint a = first + seg * (sides + 1) + q, b = a + 1;
    return (h & 1) == 0 ? uint3(a, b, a + sides + 1) : uint3(b, b + sides + 1, a + sides + 1);
}

/// A planted tree's shape: dynamic-LOD meshlets for crown core (0), trunk (1), branches, twigs, and alpha-masked leaf cards.
[Tag]
struct TreeMesh : IGeometry
{
    static uint meshlets(Entity e)
    {
        Tree t = trees[world.get<PlantedTree>(e).cell];
        float far = distance(crownMiddle(t), eyeOn(float2(1)).position);
        return 2 + shownBranches(t, far) + shownTwigLaunches(t, far) + treeClusters(t, far);
    }

    static uint2 counts(Entity e, uint m)
    {
        if (m == 0)
            return uint2(26, 48);
        if (m == 1)
            return uint2(45, 64);
        Tree t = trees[world.get<PlantedTree>(e).cell];
        float far = distance(crownMiddle(t), eyeOn(float2(1)).position);
        uint branches = shownBranches(t, far);
        if (m < 2 + branches)
            return uint2(35, 48);
        if (m < 2 + branches + shownTwigLaunches(t, far))
            return uint2(60, 64);
        return uint2(64, 32);
    }

    static MeshVertex corner(Entity e, uint m, uint k)
    {
        uint cell = world.get<PlantedTree>(e).cell;
        Tree t = trees[cell];
        float3 mid = crownMiddle(t);
        float2 radii = crownRadii(t);
        float far = distance(mid, eyeOn(float2(1)).position);
        uint form = formOf(t), stems = form * FormStems;
        uint branches = shownBranches(t, far), twigLaunches = shownTwigLaunches(t, far);
        TreeForm shape = forms[form];

        if (m == 0)
        {
            // The crown's core: a lumpy shell in its leaves' colour, shadowed, showing between the leaf cards.
            float full = leafFullness(far);
            float vCoord = k == 0 ? 1 : k == 25 ? -1 : float3(0.6, 0, -0.6)[(k - 1) / 8];
            float a = float((k - 1) % 8) * (TAU / 8) + float((k - 1) / 8) * 0.39 + float(t.seed % 7);
            float lump = k == 0 || k == 25 ? 1 : 0.84 + 0.3 * random(float2(t.seed, k));
            float span = lerp(0.5, 0.82, full);
            float across = crownProfile(t.kind, vCoord) * radii.x * lump * span;
            float3 d = float3(cos(a) * across, -vCoord * radii.y * span, sin(a) * across);
            MeshVertex v = {};
            v.position = swayed(t, mid + d);
            v.normal = normalize(float3(d.x / radii.x, d.y / radii.y, d.z / radii.x) + float3(0, t.kind == PineTree ? -0.3 : 0, 0));
            return v;
        }
        if (m == 1)
            return stemVertex(t, formStems[stems], k, 5, 8, 1, true);
        if (m < 2 + branches)
            return stemVertex(t, formStems[stems + 1 + (m - 2)], k, 5, 6, 1, false);
        if (m < 2 + branches + twigLaunches)
        {
            uint first = (m - 2 - branches) * 4, which = min(k / 15, 3u);
            uint twig = min(first + which, max(shape.twigs, 1u) - 1);
            return stemVertex(t, formStems[stems + 1 + MostBranches + twig], k % 15, 3, 4, 2, false);
        }

        // Sixteen leaf cards on the twigs' leaf clusters.
        uint count = treeClusters(t, far);
        uint cards = count * CardsPerLaunch;
        uint j = k / 4u, c = k % 4u;
        uint card = (m - 2 - branches - twigLaunches) * CardsPerLaunch + j;
        float3 fr = random3(float2(cell * 64u + card, 31));
        uint spots = max(shape.leaves, 1u);
        uint spot = min(uint((float(card) + fr.x * 0.99) * float(spots) / float(cards)), spots - 1);
        float4 leaf = formLeaves[form * FormLeaves + spot];
        float stretch = 0.5 * (t.crown / shape.reach + t.tall / shape.height);
        float3 centre = swayed(t, placed(t, leaf.xyz)) + (fr - 0.5) * leaf.w * stretch * 0.3;
        float3 outward = normalize(centre - mid + float3(0, t.kind == PineTree ? 0 : -radii.y * 0.2, 0));
        float3 face = normalize(outward + (random3(float2(card, cell)) - 0.5) * 1.4);
        float3 s0 = across(face), u0 = cross(face, s0);
        float spin = fr.y * TAU;
        float3 side = s0 * cos(spin) + u0 * sin(spin), up = cross(face, side);
        float cardHalf = leaf.w * stretch * 0.7 * sqrt(max(float(spots) / float(cards), 1.0)) * (0.8 + 0.4 * fr.z);
        cardHalf = clamp(cardHalf, 6, max(radii.x * 0.8, 8));
        float2 cr = float2(c == 1u || c == 2u ? 1 : -1, c >= 2u ? 1 : -1);
        float flutter = sin(time * 2.6 + float(cell) + float(card) * 0.7) * cardHalf * 0.04;
        float3 p = centre + side * cr.x * cardHalf + up * cr.y * cardHalf + face * flutter * cr.y;
        float grid = leafGrid(t, far);
        MeshVertex v = {};
        v.position = p;
        v.normal = normalize(lerp(face, normalize(p - mid), 0.6));
        v.u = (cr.x * 0.5 + 0.5) * grid;
        v.v = (cr.y * 0.5 + 0.5) * grid;
        return v;
    }

    static uint3 triangle(Entity e, uint m, uint tri)
    {
        if (m == 0)
            return shellTriangle(tri);
        if (m == 1)
            return stemTriangle(tri, 0, 8);
        Tree t = trees[world.get<PlantedTree>(e).cell];
        float far = distance(crownMiddle(t), eyeOn(float2(1)).position);
        uint branches = shownBranches(t, far);
        if (m < 2 + branches)
            return stemTriangle(tri, 0, 6);
        uint twigLaunches = shownTwigLaunches(t, far);
        if (m < 2 + branches + twigLaunches)
        {
            uint first = (m - 2 - branches) * 4;
            if (first + tri / 16 >= forms[formOf(t)].twigs)
                return uint3(0);
            return stemTriangle(tri % 16, (tri / 16) * 15, 4);
        }
        uint q = (tri / 2u) * 4u;
        return (tri & 1u) == 0 ? uint3(q, q + 1, q + 2) : uint3(q, q + 2, q + 3);
    }

    static bool covers(Entity e, uint m, float2 uv)
    {
        if (m < 2)
            return true;
        Tree t = trees[world.get<PlantedTree>(e).cell];
        float far = distance(crownMiddle(t), eyeOn(float2(1)).position);
        if (m < 2 + shownBranches(t, far) + shownTwigLaunches(t, far))
            return true;
        return leafAt(t, uv, leafGrid(t, far), leafFullness(far)).w >= 0;
    }

    static bool shows(Entity e)
    {
        Tree t = trees[world.get<PlantedTree>(e).cell];
        float3 mid = crownMiddle(t);
        float2 radii = crownRadii(t);
        return inView(mid, max(radii.x, radii.y) + 20, t.kind == BushTree ? 5000 : 11000);
    }
};

[MeshDraw(shade: treeSeen, counts: treeCounts, copies: forestTrees)]
MeshPart treeDrawn(MeshPart m) => forestTrees.drawn(m, clusters, eyeOn(boxSize));
uint2 treeCounts() => forestTrees.counts(clusters);
IdTexels treeSeen(ItemInput i) => forestTrees.seen(i, clusters);

/// The bark's relief at (`u` round the stem, `v` along it), both in world units: 0 deep in a furrow, 1 on a plate.
float barkRelief(Tree t, float u, float v)
{
    if (t.kind == BirchTree)
        return 0.75 + 0.25 * noise.perlin(float2(u / 6, v / 2) / sqrt(max(t.trunk, 3) / 7));
    // Pines in short scaly plates, oaks in long furrowed ridges.
    float grain = sqrt(max(t.trunk, 3) / 7);
    float2 q = (t.kind == PineTree ? float2(u / 2.6, v / 5) : float2(u / 2.2, v / 16)) / grain;
    float ridge = 1 - abs(noise.perlin(q) * 2 - 1);
    return saturate(pow(ridge, 0.6) * (0.75 + 0.5 * noise.perlin(q * 3.1 + 7)));
}

float3 barkTint(Tree t, float3 w, float2 uv, float relief, float up)
{
    float3 plate = t.kind == PineTree ? float3(0.27, 0.15, 0.09) : float3(0.22, 0.18, 0.14);
    if (t.kind == BirchTree)
    {
        float mark = step(0.7, noise.perlin(float2(uv.x / 5, uv.y / 3.5)));
        plate = lerp(float3(0.74, 0.72, 0.66), float3(0.08, 0.07, 0.06), mark);
    }
    float3 c = plate * lerp(t.kind == BirchTree ? 0.85 : 0.35, 1.05, relief);
    // Moss creeping up the foot.
    float moss = saturate(1 - up / max(t.tall * 0.25, 1)) * smoothstep(0.45, 0.75, noise.perlin(w.xz / 9 + w.y / 20));
    return lerp(c, float3(0.13, 0.17, 0.06) * (0.8 + 0.4 * relief), moss * (t.kind == BirchTree ? 0.4 : 0.75));
}

/// Trees and bushes: the G-buffer at the pixels showing them.
[Pixels]
void treeFoliage(ItemInput i, Canvas canvas)
{
    TilePixel tp = tiles.pixel<TreeFoliage>(canvas);
    if (!tp.inside)
        return;
    VisPoint p = seen().at(tp.pixel, eyeOn(canvas.size), tp.centred).on<TreeFoliage>(clusters);
    if (!p.found)
        return;
    Tree t = trees[world.get<PlantedTree>(p.entity).cell];
    float3 n = normalize(p.normal);
    float3 w = p.position;
    float far = distance(crownMiddle(t), eyeOn(float2(1)).position);
    float full = leafFullness(far);
    gWorld[tp.pixel] = float4(w, 1);
    if (p.meshlet == 0)
    {
        // The dark core showing between the cards.
        float3 jitter = float3(noise.perlin(w / 7), noise.perlin(w / 7 + 13.7), noise.perlin(w / 7 + 29.1)) - 0.5;
        gAlbedo[tp.pixel] = float4(leafTint(t) * lerp(0.35, 0.7, full) * (0.8 + 0.35 * noise.perlin(w / 11)), 9);
        gNormal[tp.pixel] = float4(normalize(n + jitter * 0.5), 0);
        return;
    }
    uint barkEnd = 2 + shownBranches(t, far) + shownTwigLaunches(t, far);
    if (p.meshlet < barkEnd)
    {
        // Bark: finite-difference furrow slope tips the normal so ridges catch the light.
        float2 uv = p.uv;
        float relief = barkRelief(t, uv.x, uv.y);
        float du = barkRelief(t, uv.x + 0.4, uv.y) - relief;
        float dv = barkRelief(t, uv.x, uv.y + 0.4) - relief;
        float3 tang = across(n), bitang = cross(n, tang);
        gAlbedo[tp.pixel] = float4(barkTint(t, w, uv, relief, -w.y - t.alt), 6);
        gNormal[tp.pixel] = float4(normalize(n - (tang * du + bitang * dv) * 1.4), 0);
        return;
    }
    float4 leaf = leafAt(t, p.uv, leafGrid(t, far), full);
    float3 tilt = (random3(leaf.xy + float(t.seed)) - 0.5) * 0.9;
    float3 tint = leafTint(t) * (0.72 + 0.5 * leaf.z) * (0.85 + 0.25 * noise.perlin(w / 13));
    // Lighter toward the tip.
    tint *= 1 + 0.18 * max(leaf.w, 0.0);
    gAlbedo[tp.pixel] = float4(tint, 9);
    gNormal[tp.pixel] = float4(normalize(n + tilt), 0);
}

/// The leaf under `uv` on a card `grid` leaves across: its cell (xy), a shade roll (z) and how far along it (w, 0 at
/// the stalk to 1 at the tip), or w < 0 for none. Each cell holds one leaf at a slant, kept more often toward the card's
/// middle so every card is a ragged round cluster; the four nearest cells are asked so leaves overlap their borders.
float4 leafAt(Tree t, float2 uv, float grid, float full)
{
    bool needles = t.kind == PineTree;
    float2 base = floor(uv - 0.5);
    float4 best = float4(0, 0, 0, -1);
    float bestEdge = 1;
    for (uint k = 0; k < 4; k++)
    {
        float2 cell = base + float2(k & 1u, k >> 1u);
        float3 r = random3(cell + float2(t.seed % 97, 3));
        float2 centre = cell + 0.5 + (r.xy - 0.5) * 0.6;
        float2 fromMiddle = centre / grid * 2 - 1;
        if (r.z > 1.15 + full * 0.5 - dot(fromMiddle, fromMiddle) * 0.9)
            continue;
        float ang = r.x * TAU * 3;
        float2 l = rotate(uv - centre, ang);
        float len = (needles ? 0.85 : 0.62) * (1 + 0.3 * full), wid = (needles ? 0.07 : 0.27) * (1 + 1.2 * full);
        float along = l.x / len;
        float edge = abs(l.y) / max(wid * (1 - along * along), 1e-3);
        if (abs(along) < 1 && edge < bestEdge)
        {
            bestEdge = edge;
            best = float4(cell, r.y, along * 0.5 + 0.5);
        }
    }
    if (best.w >= 0 && bestEdge < 0.12 && !needles)
        best.z -= 0.25;
    return best;
}
