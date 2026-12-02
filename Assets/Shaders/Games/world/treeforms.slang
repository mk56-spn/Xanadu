// Tree forms: the shapes every tree in the world is drawn from, grown once by Weber and Penn's parametric model
// ("Creation and Rendering of Realistic Trees", 1995; Blender's Sapling grows its trees the same way). A form is a
// trunk, branches off it and twigs off those, every stem a curve of five points with a radius at each. Branches leave
// their parent at a down angle and go round it by the golden angle; how len each is follows the crown's shape
// (round for oaks, a cone for pines, a flame for poplars); each one bends as it grows, up toward the light or down
// under its own weight. Leaf clusters hang off the twigs. Eight forms of each kind and one for the great oak; a tree
// takes one by its seed, turned and stretched to fill its own crown.
//
// Form space: y up, the trunk's foot at the origin, lengths in the trunk's own length, radii in its foot's radius.

static const uint FormVariants = 8;
static const uint GiantForm = 40;                  // five kinds of eight
static const uint Forms = 41;
static const uint MostBranches = 24;
static const uint TwigsEach = 6;
static const uint FormStems = 169;                 // the trunk, MostBranches, TwigsEach on each
static const uint FormLeaves = 256;
static const uint AllFormStems = 6929;             // Forms * FormStems
static const uint AllFormLeaves = 10496;           // Forms * FormLeaves

struct Stem
{
    float4 p0, p1, p2, p3, p4;     // the curve, xyz and radius
};

struct TreeForm
{
    uint branches;          // stems 1.. are branches, then twigs
    uint twigs;
    uint leaves;
    float height;           // its top, and how far it reaches out, for stretching onto a tree
    float reach;
};

[Cached] [Size(Forms)] List<TreeForm> forms;
[Cached] [Size(AllFormStems)] List<Stem> formStems;
[Cached] [Size(AllFormLeaves)] List<float4> formLeaves;      // a cluster's middle and size

float4 stemPoint(Stem s, uint k) => k == 0 ? s.p0 : k == 1 ? s.p1 : k == 2 ? s.p2 : k == 3 ? s.p3 : s.p4;

/// Where along a stem `f` of the way up (0..1) is, as a point and radius.
float4 stemAt(Stem s, float f)
{
    float x = saturate(f) * 4;
    uint k = min(uint(x), 3u);
    return lerp(stemPoint(s, k), stemPoint(s, k + 1), x - float(k));
}

float3 stemWay(Stem s, float f)
{
    uint k = min(uint(saturate(f) * 4), 3u);
    return normalize(stemPoint(s, k + 1).xyz - stemPoint(s, k).xyz);
}

/// How one kind grows.
struct Species
{
    uint branches, twigs;
    float bare;             // the share of the trunk below its first branch
    float down1, down2;     // how far branches and twigs lean off their parent, radians
    float long1, long2;     // their length, as a share of the trunk and of their branch
    float bend0, bend1, bend2;  // per unit length: + bends up toward the light, - droops
    float wobble;
    uint shape;             // 0 round, 1 cone, 2 flame, 3 even
    bool whorls;
};

Species speciesOf(uint kind, bool giant)
{
    Species s;
    s.whorls = false;
    s.wobble = 0.12;
    if (giant)
    {
        s.branches = 11; s.twigs = 6; s.bare = 0.28; s.down1 = 1.15; s.down2 = 0.75; s.long1 = 0.95; s.long2 = 0.5;
        s.bend0 = 0.0; s.bend1 = 0.55; s.bend2 = 0.4; s.wobble = 0.22; s.shape = 0;
    }
    else if (kind == PineTree)
    {
        s.branches = 24; s.twigs = 3; s.bare = 0.16; s.down1 = 1.75; s.down2 = 0.9; s.long1 = 0.36; s.long2 = 0.4;
        s.bend0 = 0.0; s.bend1 = 0.25; s.bend2 = 0.0; s.wobble = 0.05; s.shape = 1; s.whorls = true;
    }
    else if (kind == PoplarTree)
    {
        s.branches = 22; s.twigs = 3; s.bare = 0.1; s.down1 = 0.38; s.down2 = 0.5; s.long1 = 0.3; s.long2 = 0.45;
        s.bend0 = 0.0; s.bend1 = 0.6; s.bend2 = 0.3; s.wobble = 0.06; s.shape = 2;
    }
    else if (kind == BirchTree)
    {
        s.branches = 18; s.twigs = 5; s.bare = 0.3; s.down1 = 0.75; s.down2 = 0.8; s.long1 = 0.42; s.long2 = 0.5;
        s.bend0 = 0.0; s.bend1 = 0.15; s.bend2 = -1.4; s.wobble = 0.1; s.shape = 2;
    }
    else if (kind == BushTree)
    {
        s.branches = 12; s.twigs = 5; s.bare = 0.0; s.down1 = 0.8; s.down2 = 0.8; s.long1 = 0.9; s.long2 = 0.5;
        s.bend0 = 0.0; s.bend1 = 0.5; s.bend2 = 0.3; s.wobble = 0.2; s.shape = 3;
    }
    else
    {
        s.branches = 14; s.twigs = 6; s.bare = 0.3; s.down1 = 0.95; s.down2 = 0.75; s.long1 = 0.62; s.long2 = 0.5;
        s.bend0 = 0.0; s.bend1 = 0.45; s.bend2 = 0.3; s.wobble = 0.2; s.shape = 0;
    }
    return s;
}

/// How len a branch is at `f` up the crown (0 its first branch, 1 the top).
float crownShape(uint shape, float f)
{
    if (shape == 0)
        return 0.3 + 0.7 * sin(3.14159265 * saturate(0.25 + f * 0.75));
    if (shape == 1)
        return 1 - 0.85 * f;
    if (shape == 2)
        return f < 0.6 ? 0.45 + 0.55 * f / 0.6 : 1 - 0.85 * (f - 0.6) / 0.4;
    return 1;
}

/// A unit vector at right angles to `d`.
float3 across(float3 d) => normalize(cross(d, abs(d.y) > 0.9 ? float3(1, 0, 0) : float3(0, 1, 0)));

/// Grows one stem from `from` along `way`, `len` in all, tapering from `r0` to `r1`: four steps, each turning toward
/// the light (or away, drooping) by `bend` per unit length, plus a wobble of its own.
Stem grow(float3 from, float3 way, float len, float r0, float r1, float bend, float wobble, float seed)
{
    float4 p[5];
    float3 at = from, d = way;
    float stride = len / 4;
    for (uint k = 0; k < 5; k++)
    {
        p[k] = float4(at, lerp(r0, r1, float(k) / 4));
        float3 w = random3(float2(seed, k + 11)) - 0.5;
        d = normalize(d + float3(0, bend * stride, 0) + w * wobble);
        at += d * stride;
    }
    Stem s = { p[0], p[1], p[2], p[3], p[4] };
    return s;
}

[Pass(64, over: Forms)]
void growForms(uint i)
{
    bool giant = i == GiantForm;
    uint kind = giant ? OakTree : i / FormVariants;
    Species sp = speciesOf(kind, giant);
    float seed = float(i) * 17.3;
    uint base = i * FormStems, leafBase = i * FormLeaves;
    uint leaves = 0;
    float top = 0, reach = 0;

    // The trunk: up, leaning a touch and bending back, a bush's barely above the ground before it splits.
    float trunkLong = kind == BushTree ? 0.35 : 1;
    float3 lean = float3(random(float2(seed, 1)) - 0.5, 0, random(float2(seed, 2)) - 0.5) * (kind == PineTree || kind == PoplarTree ? 0.06 : 0.22);
    Stem trunk = grow(float3(0), normalize(float3(0, 1, 0) + lean), trunkLong, 1, kind == PineTree ? 0.08 : 0.3, 0, sp.wobble * 0.4, seed);
    formStems[base] = trunk;

    uint branches = min(sp.branches + uint(random(float2(seed, 3)) * 3), MostBranches);
    uint twigs = 0;
    for (uint b = 0; b < branches; b++)
    {
        float3 r = random3(float2(seed + b, 5));
        float f = (float(b) + 0.3 + 0.4 * r.x) / float(branches);
        if (sp.whorls)
            f = (floor(float(b) / 4) + 0.5) / ceil(float(branches) / 4);
        float up = sp.bare + (1 - sp.bare) * f * (kind == BushTree ? 0.6 : 0.97);
        float4 on = stemAt(trunk, up);
        float3 axis = stemWay(trunk, up), side = across(axis), other = cross(axis, side);
        float turn = sp.whorls ? float(b % 4) * (TAU / 4) + floor(float(b) / 4) * 0.7 : float(b) * 2.39996;
        turn += (r.y - 0.5) * 0.5;
        float down = sp.down1 * (0.85 + 0.3 * r.z) * (sp.whorls ? lerp(1, 0.75, f) : 1);
        float3 way = normalize(axis * cos(down) + (side * cos(turn) + other * sin(turn)) * sin(down));
        float len = sp.long1 * crownShape(sp.shape, f) * (0.85 + 0.3 * r.x) * (giant ? 1.0 : 1.0);
        float r0 = on.w * (giant ? 0.6 : kind == PineTree ? 0.32 : 0.55) * (0.6 + 0.4 * crownShape(sp.shape, f));
        Stem branch = grow(on.xyz, way, len, r0, r0 * 0.1, sp.bend1, sp.wobble, seed + b * 3.1);
        formStems[base + 1 + b] = branch;

        uint each = min(sp.twigs, TwigsEach);
        for (uint k = 0; k < each; k++)
        {
            float3 q = random3(float2(seed + b * 13 + k, 9));
            float g = 0.3 + 0.7 * (float(k) + 0.5 * q.x) / float(each);
            float4 at = stemAt(branch, g);
            float3 ax = stemWay(branch, g), sd = across(ax), ot = cross(ax, sd);
            float tw = float(k) * 2.39996 + q.y;
            float3 w2 = normalize(ax * cos(sp.down2) + (sd * cos(tw) + ot * sin(tw)) * sin(sp.down2));
            float l2 = len * sp.long2 * (1 - 0.45 * g) * (0.8 + 0.4 * q.z);
            Stem twig = grow(at.xyz, w2, l2, max(at.w * 0.5, 0.02), 0.015, sp.bend2, sp.wobble, seed + b * 7.7 + k);
            formStems[base + 1 + MostBranches + twigs] = twig;
            twigs++;
            // Leaves bunch along the twig's outer half and at its tip.
            for (uint s = 0; s < 2 && leaves < FormLeaves; s++)
            {
                float4 spot = stemAt(twig, s == 0 ? 0.55 : 1);
                formLeaves[leafBase + leaves] = float4(spot.xyz, l2 * (s == 0 ? 0.6 : 0.75));
                leaves++;
            }
        }
        // And where a branch ends past its last twig.
        if (leaves < FormLeaves)
        {
            formLeaves[leafBase + leaves] = float4(branch.p4.xyz, len * 0.3);
            leaves++;
        }
    }
    // Pines and poplars: needles and leaves along the branches themselves too.
    if (kind == PineTree || kind == PoplarTree)
        for (uint b = 0; b < branches && leaves < FormLeaves; b++)
            for (uint s = 1; s < 4 && leaves < FormLeaves; s++)
            {
                Stem st = formStems[base + 1 + b];
                float4 spot = stemPoint(st, s);
                formLeaves[leafBase + leaves] = float4(spot.xyz, distance(st.p0.xyz, st.p4.xyz) * 0.35);
                leaves++;
            }
    if (kind == PineTree && leaves < FormLeaves)
    {
        formLeaves[leafBase + leaves] = float4(trunk.p4.xyz, 0.12);
        leaves++;
    }

    for (uint k = 0; k < leaves; k++)
    {
        float4 l = formLeaves[leafBase + k];
        top = max(top, l.y + l.w * 0.5);
        reach = max(reach, length(l.xz) + l.w * 0.5);
    }
    TreeForm form;
    form.branches = branches;
    form.twigs = twigs;
    form.leaves = leaves;
    form.height = max(top, trunk.p4.y);
    form.reach = max(reach, 0.05);
    forms[i] = form;
}
