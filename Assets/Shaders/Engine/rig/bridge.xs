// Bridged parts (RigBridge): shapes worked out from the bones every frame rather than carried whole. A torso is a
// curved quad between the shoulders and hips, a limb a tapered tube between two joints, and a pinned shape is the
// part's own art with some points held to bones. `bridge` (a thread a bridged part) lays each polygon's cage out in
// rig space and triangulates it as ArtMesh does: the hull (every on-curve point, plus the control of each segment that
// bends inward) by ear clipping, then one triangle per bent segment for the draw to trim to the curve. A polygon gets
// a fixed number of triangles; those it doesn't need are left empty.
import xanadu;

const uint BRIDGE_PINS = 0, BRIDGE_TORSO = 1, BRIDGE_TUBE = 2;

/// One bridged part this frame, of instance `instance`. A torso's `bones` are top left, top right, bottom left and
/// bottom right, `shape0` its top and bottom margins and waist pinch; a tube's are its two joints (the second -1 for
/// none: then it runs to `tip` in the first's space, when `hasTip`), `shape0` its start, middle and end widths and cap
/// roundness, `shape1.x` its elbow bulge.
struct BridgeRun
{
    uint kind, instance, part, firstPolygon;
    uint polygons, pad0, pad1, pad2;
    int4 bones;
    float4 shape0;
    float4 shape1;
    float2 tip;
    uint hasTip, pad3;
};

/// One polygon of a bridged part: `count` cage points (from `firstSource` for a pinned shape), a curve shape or
/// plain, its scratch room at `firstCage`, and its `capacity` triangles at `firstOut` of `bridgeCorners`.
struct BridgePolygon
{
    uint firstSource, count, curve, firstCage;
    uint firstOut, capacity, pad0, pad1;
    float4 fill;
};

/// A point of a pinned shape, in the part's space, and the pins that hold it.
struct BridgeSource
{
    float2 at;
    uint firstPin, pins;
};

struct BridgePin
{
    int bone;
    float weight;
    float2 offset;
};

inbox BridgeRun bridgeRuns;
inbox BridgePolygon bridgePolygons;
inbox BridgeSource bridgeSources;
inbox BridgePin bridgePins;
/// Scratch, a polygon's room each: its cage, its hull, and the hull points not yet clipped off.
list float2 bridgeCage[];
list float2 bridgeHull[];
list uint bridgeLeft[];
/// The triangles made, three corners each, in rig space.
list RigCorner bridgeCorners[];
/// Each bridged part's box this frame, its cage's bounds (corner, size): what a shaded one's texture spots run across.
list float4 bridgeBoxes[];

[Default(0)] uniform int bridgeCount;

float2 jointAt(BridgeRun r, int bone) { return boneWorld[instances[r.instance].firstJoint + bone].at; }

float crossOf(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }

void setCage(BridgePolygon p, uint k, float2 at) { bridgeCage[p.firstCage + k] = at; }

/// The curved quad between shoulders and hips (RigBridge.EvaluateTorsoQuad).
void torsoCage(BridgeRun r, BridgePolygon p)
{
    float2 tl = jointAt(r, r.bones.x), tr = jointAt(r, r.bones.y), bl = jointAt(r, r.bones.z), br = jointAt(r, r.bones.w);
    float2 topMid = (tl + tr) * 0.5, botMid = (bl + br) * 0.5;
    float2 up = topMid - botMid;
    float height = length(up);
    up = height > 1e-3 ? up / height : float2(0.0, -1.0);
    float2 right = float2(-up.y, up.x);
    // At least this thick, even turned side-on.
    const float minHalf = 9.0;
    if (abs(dot(tr - tl, right)) < minHalf * 2.0)
    {
        tl = topMid - right * minHalf;
        tr = topMid + right * minHalf;
    }
    if (abs(dot(br - bl, right)) < minHalf * 1.6)
    {
        bl = botMid - right * (minHalf * 0.8);
        br = botMid + right * (minHalf * 0.8);
    }
    if (dot(tr - tl, right) < 0.0)
    {
        float2 t = tl; tl = tr; tr = t;
    }
    if (dot(br - bl, right) < 0.0)
    {
        float2 t = bl; bl = br; br = t;
    }
    float topMargin = r.shape0.x, bottomMargin = r.shape0.y;
    tl += up * (topMargin * 0.5);
    tr += up * (topMargin * 0.5);
    bl -= up * (bottomMargin * 0.5);
    br -= up * (bottomMargin * 0.5);
    float pinch = clamp(r.shape0.z, -0.4, 0.45) * (length(tr - tl) + length(br - bl)) * 0.5;
    setCage(p, 0, tl);
    setCage(p, 1, (tl + tr) * 0.5 + up * topMargin);
    setCage(p, 2, tr);
    setCage(p, 3, (tr + br) * 0.5 - right * pinch);
    setCage(p, 4, br);
    setCage(p, 5, (br + bl) * 0.5 - up * bottomMargin);
    setCage(p, 6, bl);
    setCage(p, 7, (bl + tl) * 0.5 + right * pinch);
}

/// The tapered tube between two joints (RigBridge.EvaluateLimbTube).
void tubeCage(BridgeRun r, BridgePolygon p)
{
    float2 a = jointAt(r, r.bones.x), b;
    if (r.bones.y >= 0)
        b = jointAt(r, r.bones.y);
    else if (r.hasTip != 0)
        b = boneWorld[instances[r.instance].firstJoint + r.bones.x].apply(r.tip);
    else
        b = a + float2(0.0, max(r.shape0.x, 12.0));
    float2 delta = b - a;
    float size = length(delta);
    float2 dir = size > 1e-3 ? delta / size : float2(0.0, 1.0);
    if (size < 2.0)
        b = a + dir * 2.0;
    float2 perp = float2(-dir.y, dir.x);
    float rA = max(1.0, r.shape0.x * 0.5), rMid = max(1.0, r.shape0.y * 0.5), rB = max(1.0, r.shape0.z * 0.5);
    float round = clamp(r.shape0.w, 0.0, 1.5), bulge = r.shape1.x;
    float2 mid = (a + b) * 0.5;
    setCage(p, 0, a - perp * rA);
    setCage(p, 1, a - dir * (rA * round));
    setCage(p, 2, a + perp * rA);
    setCage(p, 3, mid + perp * (rMid * (1.0 + bulge)));
    setCage(p, 4, b + perp * rB);
    setCage(p, 5, b + dir * (rB * round));
    setCage(p, 6, b - perp * rB);
    setCage(p, 7, mid - perp * (rMid * (1.0 - bulge * 0.35)));
}

/// The part's own art, placed as the part is, with every pinned point the weighted mean of its pins on their bones.
void pinnedCage(BridgeRun r, BridgePolygon p)
{
    RigPlace place = partWorld[instances[r.instance].firstPart + r.part];
    for (uint k = 0; k < p.count; k++)
    {
        BridgeSource s = bridgeSources[p.firstSource + k];
        float2 at = place.apply(s.at), sum = float2(0.0);
        float weight = 0.0;
        for (uint q = 0; q < s.pins; q++)
        {
            BridgePin pin = bridgePins[s.firstPin + q];
            sum += boneWorld[instances[r.instance].firstJoint + pin.bone].apply(pin.offset) * pin.weight;
            weight += pin.weight;
        }
        setCage(p, k, weight > 1e-6 ? sum / weight : at);
    }
}

void writeTriangle(BridgePolygon p, uint slot, float2 a, float2 b, float2 c, uint curve)
{
    float2 at[3] = { a, b, c };
    for (uint k = 0; k < 3; k++)
    {
        RigCorner corner = { at[k], at[k], p.fill, curve, NO_SKIN, 0, 0 };
        bridgeCorners[p.firstOut + slot * 3 + k] = corner;
    }
}

float turn(float2 a, float2 b, float2 c) { return (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x); }

/// Ear clipping, either winding, as Triangulate.Polygon: the hull's `count` points into triangles from slot 0.
uint clipEars(BridgePolygon p, uint count)
{
    if (count < 3)
        return 0;
    float area = 0.0;
    for (uint i = 0, j = count - 1; i < count; j = i++)
        area += crossOf(bridgeHull[p.firstCage + j], bridgeHull[p.firstCage + i]);
    float winding = area >= 0.0 ? 1.0 : -1.0;
    for (uint i = 0; i < count; i++)
        bridgeLeft[p.firstCage + i] = i;
    uint left = count, made = 0, at = 0, guard = count * count;
    while (left > 3 && guard > 0)
    {
        guard--;
        uint ia = bridgeLeft[p.firstCage + (at + left - 1) % left], ib = bridgeLeft[p.firstCage + at % left];
        uint ic = bridgeLeft[p.firstCage + (at + 1) % left];
        float2 a = bridgeHull[p.firstCage + ia], b = bridgeHull[p.firstCage + ib], c = bridgeHull[p.firstCage + ic];
        bool ear = turn(a, b, c) * winding > 0.0;
        for (uint k = 0; k < left && ear; k++)
        {
            uint i = bridgeLeft[p.firstCage + k];
            if (i == ia || i == ib || i == ic)
                continue;
            float2 q = bridgeHull[p.firstCage + i];
            ear = !(turn(a, b, q) * winding >= 0.0 && turn(b, c, q) * winding >= 0.0 && turn(c, a, q) * winding >= 0.0);
        }
        if (ear)
        {
            writeTriangle(p, made++, a, b, c, 0);
            uint gone = at % left;
            for (uint k = gone; k + 1 < left; k++)
                bridgeLeft[p.firstCage + k] = bridgeLeft[p.firstCage + k + 1];
            left--;
            continue;
        }
        at = (at + 1) % left;
    }
    // Three left, or a self-crossing outline with no clean ears: fan the rest so something still draws.
    for (uint i = 1; i + 1 < left; i++)
    {
        writeTriangle(p, made++, bridgeHull[p.firstCage + bridgeLeft[p.firstCage]],
            bridgeHull[p.firstCage + bridgeLeft[p.firstCage + i]], bridgeHull[p.firstCage + bridgeLeft[p.firstCage + i + 1]], 0);
    }
    return made;
}

/// Triangulates a polygon's cage into its slots, as ArtMesh.Of does; slots left over are empty.
void triangulate(BridgePolygon p)
{
    uint made = 0;
    if (p.curve == 0)
    {
        for (uint k = 0; k < p.count; k++)
            bridgeHull[p.firstCage + k] = bridgeCage[p.firstCage + k];
        made = clipEars(p, p.count);
    }
    else if (p.count >= 4 && p.count % 2 == 0)
    {
        float area = 0.0;
        for (uint i = 0; i < p.count; i += 2)
            area += crossOf(bridgeCage[p.firstCage + i], bridgeCage[p.firstCage + (i + 2) % p.count]);
        if (abs(area) >= 1e-6)
        {
            uint hull = 0;
            for (uint i = 0; i < p.count; i += 2)
            {
                float2 from = bridgeCage[p.firstCage + i], control = bridgeCage[p.firstCage + i + 1];
                float2 to = bridgeCage[p.firstCage + (i + 2) % p.count];
                bridgeHull[p.firstCage + hull++] = from;
                float side = crossOf(to - from, control - from), chord = length(to - from);
                if (abs(side) > 1e-4 * max(1.0, chord * chord) && side * area > 0.0)
                    bridgeHull[p.firstCage + hull++] = control;
            }
            made = clipEars(p, hull);
            for (uint i = 0; i < p.count; i += 2)
            {
                float2 from = bridgeCage[p.firstCage + i], control = bridgeCage[p.firstCage + i + 1];
                float2 to = bridgeCage[p.firstCage + (i + 2) % p.count];
                float side = crossOf(to - from, control - from), chord = length(to - from);
                if (abs(side) > 1e-4 * max(1.0, chord * chord))
                    writeTriangle(p, made++, from, control, to, side * area > 0.0 ? 2 : 1);
            }
        }
    }
    float2 none = p.count > 0 ? bridgeCage[p.firstCage] : float2(0.0);
    for (; made < p.capacity; made++)
        writeTriangle(p, made, none, none, none, 0);
}

/// One bridged part a thread: its cages laid out from the bones, then triangulated.
system bridge each b < bridgeCount
    reads bridgeRuns, bridgePolygons, bridgeSources, bridgePins, instances, bones, boneWorld, partWorld
    writes bridgeCage, bridgeHull, bridgeLeft, bridgeCorners, bridgeBoxes
{
    BridgeRun r = bridgeRuns[b];
    float2 low = float2(1e30), high = float2(-1e30);
    for (uint k = 0; k < r.polygons; k++)
    {
        BridgePolygon p = bridgePolygons[r.firstPolygon + k];
        if (r.kind == BRIDGE_TORSO)
            torsoCage(r, p);
        else if (r.kind == BRIDGE_TUBE)
            tubeCage(r, p);
        else
            pinnedCage(r, p);
        for (uint i = 0; i < p.count; i++)
        {
            low = min(low, bridgeCage[p.firstCage + i]);
            high = max(high, bridgeCage[p.firstCage + i]);
        }
        triangulate(p);
    }
    bridgeBoxes[b] = high.x >= low.x ? float4(low, high - low) : float4(0.0);
}
