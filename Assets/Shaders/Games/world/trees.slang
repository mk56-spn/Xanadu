// The trees: at most one in each 64-unit cell of the world, so any point finds the trees round it by its cell alone
// (to bump into a trunk, or to ask what shades it from the sun). Rows of poplars along the cart tracks, oak and birch
// woods in the folds of the hills, a fringe along the river and pines taking over as the land climbs, none above the
// tree line, on the steep, on a road, a field, a yard or anything built. Each tree draws as a trunk, a dark core and
// cards of cut-out leaves spread through the crown: many small ones close by, fewer and bigger far off, so the outline
// is always ragged leaves and never a smooth lump.

static const uint TreeSide = 256;
static const float TreeCell = 64;
static const uint MostTrees = 65536;               // TreeSide squared
static const uint OakTree = 0, PoplarTree = 1, PineTree = 2, BirchTree = 3, BushTree = 4;
static const uint CardsPerLaunch = 16;
static const uint Limbs = 6;                       // the great oak's boughs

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

/// How many launches of sixteen leaf cards tree `copy` draws this frame: at least one however far, more close by.
uint treeClusters(Tree t, float far) => t.tall > 500 ? (far < 3000 ? 40u : 12u) : t.kind == BushTree ? (far < 500 ? 4u : far < 1200 ? 2u : 1u)
    : far < 700 ? 12u : far < 1400 ? 6u : far < 2600 ? 3u : 2u;

/// How big one leaf is on the cards, growing with distance so far trees don't fizz.
/// How much fuller the leaves grow with distance (0 close, 1 far), so far crowns read solid instead of see-through.
float leafFullness(float far) => saturate((far - 500) / 2500);

float leafSize(Tree t, float far) => max(t.kind == PineTree ? 9.0 : 11.0, far * 0.011) * (t.tall > 500 ? 1.4 : 1.0);

uint treeShows()
{
    Tree t = trees[copy];
    if (t.tall <= 0)
        return 0;
    float3 mid = crownMiddle(t);
    float2 radii = crownRadii(t);
    if (!inView(mid, max(radii.x, radii.y) + 20, t.kind == BushTree ? 5000 : 11000))
        return 0;
    float far = distance(mid, eyeOn(float2(1)).position);
    return 1 + treeClusters(t, far) + (t.tall > 500 ? Limbs : 0u);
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

[MeshDraw(64, 64, shade: treeLook, task: treeShows, copies: MostTrees)]
MeshPart treeParts(MeshPart m)
{
    Tree t = trees[copy];
    float3 mid = crownMiddle(t);
    float2 radii = crownRadii(t);
    float3 tint = leafTint(t);
    if (launch == 0)
    {
        float full = leafFullness(distance(mid, eyeOn(float2(1)).position));
        uint k = min(m.thread, 41u);
        float3 p, n;
        float part = 0;
        if (k < 16)
        {
            // The trunk: eight sides, flared at the foot, up into the crown.
            float a = float(k % 8) * (TAU / 8);
            bool top = k >= 8;
            float rad = t.trunk * (top ? 0.5 : 1.3);
            float alt = top ? trunkTop(t) + (t.kind == PineTree ? radii.y * 0.9 : radii.y * 0.6) : t.alt - 8;
            n = float3(cos(a), 0, sin(a));
            p = float3(t.at.x, -alt, t.at.y) + n * rad;
            if (top)
                p = swayed(t, p);
        }
        else
        {
            // The crown: a lumpy shell, its own leaves' colour, darker as the core under the fronds close by.
            uint q = k - 16;
            float v = q == 0 ? 1 : q == 25 ? -1 : float3(0.6, 0, -0.6)[(q - 1) / 8];
            float a = float((q - 1) % 8) * (TAU / 8) + float((q - 1) / 8) * 0.39 + float(t.seed % 7);
            float lump = q == 0 || q == 25 ? 1 : 0.84 + 0.3 * random(float2(t.seed, q));
            float across = crownProfile(t.kind, v) * radii.x * lump * lerp(0.7, 0.86, full);
            float3 d = float3(cos(a) * across, -v * radii.y * lerp(0.78, 0.9, full), sin(a) * across);
            p = swayed(t, mid + d);
            n = normalize(float3(d.x / radii.x, d.y / radii.y, d.z / radii.x) + float3(0, t.kind == PineTree ? -0.3 : 0, 0));
            part = 1;
        }
        m.seen(p, n, eyeOn(boxSize));
        float3 c = part > 0.5 ? tint * lerp(0.4, 0.7, full) : float3(0);
        m.corner.colour = float4(c, part);

        uint tr = min(m.thread, 63u);
        if (tr < 16)
        {
            uint j = tr / 2, a = j, b = (j + 1) % 8;
            m.triangle = (tr & 1) == 0 ? uint3(a, b, a + 8) : uint3(b, b + 8, a + 8);
        }
        else
        {
            uint s = tr - 16, j = s % 8;
            uint j1 = (j + 1) % 8;
            if (s < 8)
                m.triangle = uint3(16, 17 + j1, 17 + j);
            else if (s < 40)
            {
                uint ring = (s - 8) / 16, h = (s - 8) % 16, jj = h / 2, jn = (jj + 1) % 8;
                uint a = 17 + ring * 8 + jj, b = 17 + ring * 8 + jn;
                m.triangle = (h & 1) == 0 ? uint3(a, b, a + 8) : uint3(b, b + 8, a + 8);
            }
            else
                m.triangle = uint3(41, 33 + j, 33 + j1);
        }
        return m;
    }

    uint count = treeClusters(t, distance(mid, eyeOn(float2(1)).position));
    if (launch > count)
    {
        // One of the great oak's boughs: a tapering tube from high on the trunk out and up into the crown.
        uint limb = launch - count - 1;
        float a = float(limb) * TAU / float(Limbs) + 0.4;
        float3 from = float3(t.at.x, -(t.alt + t.tall * (0.2 + 0.05 * float(limb % 3))), t.at.y);
        float3 to = swayed(t, mid + float3(cos(a) * radii.x * 0.72, radii.y * (0.15 - 0.2 * float(limb % 2)), sin(a) * radii.x * 0.72));
        return tube(m, from, to, t.trunk * 0.55, t.trunk * 0.18);
    }
    // Sixteen leaf cards, spread through the crown's volume (fibonacci round it, some deep, most near the skin), each
    // turned mostly outward; the shade cuts the leaves out of it.
    float far = distance(mid, eyeOn(float2(1)).position);
    uint cards = count * CardsPerLaunch;
    uint j = min(m.thread, 63u) / 4u, c = min(m.thread, 63u) % 4u;
    uint card = (launch - 1) * CardsPerLaunch + j;
    float3 fr = random3(float2(copy * 64u + card, 31));
    float v = 1 - 2 * (float(card) + 0.5) / float(cards);
    float a = float(card) * 2.39996 + float(t.seed % 13);
    float deep = lerp(0.62, 1.0, sqrt(fr.x));
    float across = crownProfile(t.kind, v) * radii.x * deep;
    float3 home = float3(cos(a) * across, -v * radii.y * deep, sin(a) * across);
    float3 outward = normalize(float3(home.x / radii.x, home.y / radii.y, home.z / radii.x) + float3(0, t.kind == PineTree ? 0.3 : -0.1, 0));
    float3 face = normalize(outward + (random3(float2(card, copy)) - 0.5) * 1.4);
    float3 s0 = normalize(cross(face, abs(face.y) > 0.9 ? float3(1, 0, 0) : float3(0, 1, 0)));
    float3 u0 = cross(face, s0);
    float spin = fr.y * TAU;
    float3 side = s0 * cos(spin) + u0 * sin(spin), up = cross(face, side);
    // Big enough that the cards overlap two or three deep over the crown's skin.
    float reach = sqrt(radii.x * max(radii.y, radii.x * 0.6));
    float cardHalf = clamp(reach * sqrt(30 / float(cards)), reach * 0.16, reach * 0.75) * (0.8 + 0.4 * fr.z);
    float2 corner = float2(c == 1u || c == 2u ? 1 : -1, c >= 2u ? 1 : -1);
    float3 centre = swayed(t, mid + home);
    float flutter = sin(time * 2.6 + float(copy) + float(card) * 0.7) * cardHalf * 0.04;
    float3 p = centre + side * corner.x * cardHalf + up * corner.y * cardHalf + face * flutter * corner.y;
    // Lit as part of the crown's round mass rather than as so many flat cards.
    float3 n = normalize(lerp(face, normalize(p - mid), 0.6));
    m.seen(p, n, eyeOn(boxSize));
    float grid = max(2 * cardHalf / leafSize(t, far), 1.5);
    m.corner.colour = float4((corner * 0.5 + 0.5) * grid, grid, 2 + min(leafFullness(far), 0.99));
    uint tr = min(m.thread, 31u), q = (tr / 2u) * 4u;
    m.triangle = (tr & 1u) == 0 ? uint3(q, q + 1, q + 2) : uint3(q, q + 2, q + 3);
    return m;
}

/// An eight-sided tube from `a` (radius `ra`) to `b` (radius `rb`), as bark.
MeshPart tube(MeshPart m, float3 a, float3 b, float ra, float rb)
{
    float3 along = normalize(b - a);
    float3 side = normalize(cross(along, abs(along.y) > 0.9 ? float3(1, 0, 0) : float3(0, 1, 0)));
    float3 other = cross(along, side);
    uint k = min(m.thread, 15u);
    float ang = float(k % 8) * (TAU / 8);
    float3 n = side * cos(ang) + other * sin(ang);
    bool far = k >= 8;
    m.seen((far ? b : a) + n * (far ? rb : ra), n, eyeOn(boxSize));
    m.corner.colour = float4(0);
    uint tr = min(m.thread, 15u), j = tr / 2, j1 = (j + 1) % 8;
    m.triangle = (tr & 1) == 0 ? uint3(j, j1, j + 8) : uint3(j1, j1 + 8, j + 8);
    if (m.thread >= 16)
        m.triangle = uint3(0);
    return m;
}

float3 barkTint(Tree t, float3 w)
{
    float grain = noise.perlin(float2((w.x + w.z) / 3, w.y / 26));
    if (t.kind == BirchTree)
    {
        float mark = step(0.72, noise.perlin(float2((w.x - w.z) / 5, w.y / 4)));
        return lerp(float3(0.72, 0.7, 0.64), float3(0.08, 0.07, 0.06), mark) * (0.9 + 0.1 * grain);
    }
    float3 c = t.kind == PineTree ? float3(0.22, 0.13, 0.08) : float3(0.18, 0.15, 0.12);
    return c * (0.7 + 0.5 * grain);
}

GBuffer treeLook(ItemInput i)
{
    Tree t = trees[copy];
    float3 n = normalize(i.normal);
    float3 w = i.world;
    GBuffer g;
    g.world = float4(w, 1);
    if (i.colour.a < 0.5)
    {
        g.albedo = float4(barkTint(t, w), 6);
        g.normal = float4(n, 0);
        return g;
    }
    if (i.colour.a < 1.5)
    {
        // The dark core showing between the cards.
        float3 jitter = float3(noise.perlin(w / 7), noise.perlin(w / 7 + 13.7), noise.perlin(w / 7 + 29.1)) - 0.5;
        g.albedo = float4(i.colour.rgb * (0.8 + 0.35 * noise.perlin(w / 11)), 9);
        g.normal = float4(normalize(n + jitter * 0.5), 0);
        return g;
    }
    float4 leaf = leafAt(t, i.colour.xy, i.colour.z, i.colour.a - 2);
    if (leaf.w < 0)
        discard;
    float3 tilt = (random3(leaf.xy + float(t.seed)) - 0.5) * 0.9;
    float3 tint = leafTint(t) * (0.72 + 0.5 * leaf.z) * (0.85 + 0.25 * noise.perlin(w / 13));
    // Lighter toward the tip, a faint midrib.
    tint *= 1 + 0.18 * leaf.w;
    g.albedo = float4(tint, 9);
    g.normal = float4(normalize(n + tilt), 0);
    return g;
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
