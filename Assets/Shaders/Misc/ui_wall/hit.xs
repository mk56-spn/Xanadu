// Hit-testing, every frame, as the canvas does it (ui.layout's rowHolds, the test hitLarge makes): a thread a row over
// every row. The rows stand in the world (plaza.xs), so each first meets the aim (the pointer, or the middle of the
// view with the mouse taken) in its own plane, `rise` a level out of its tower's face, and is tested there. The nearest
// along the aim wins: hitWall keeps the least distance, hitNearest finds the row at it. look.xs lights it.

struct Aim
{
    float3 from;
    float3 way;
    float2 pixel;           // where on the view it aims, in the view's own pixels (look.xs puts the dot there)
};

list Aim aim[1];
/// This frame's hit: the least distance along the aim (a float's bits), then the row at it (~0: nothing).
list uint picked[2];
list uint hitTowers[64];
list uint hitTowerCount[1];

const uint Nowhere = 0x7F800000;   // infinity's bits

/// One thread: where the aim starts and which way it goes; nothing hit yet.
system aimAt after walk once
{
    Screen s = view[0];
    float2 pixel = cursor.captured ? s.size * 0.5 : s.at;
    // A held slider takes the pointer with the mouse taken: the mouse moves the dot along it (touch.xs).
    Grab g = grab;
    if (g.active != 0)
    {
        if (cursor.captured && g.kind == Kind.Meter)
            g.pixel = clamp(g.pixel + cursor.moved / s.scale, float2(0), s.size);
        else if (!cursor.captured)
            g.pixel = s.at;
        pixel = cursor.captured && g.kind != Kind.Meter ? pixel : g.pixel;
        grab = g;
    }
    Eye eye = eyeOn(s.size);
    aim[0] = { eye.position, lookingThrough(pixel, s.size, eye), pixel };
    picked[0] = Nowhere;
    picked[1] = ~0u;
    hitTowerCount[0] = 0;
}

/// Where aim `a` crosses row `r`'s plane, in the tree's own space (inWorld undone), and how far along it (`t`, not
/// positive when it doesn't).
float2 crossing(Aim a, uint r, out float t)
{
    Shows v = shows[r];
    Placed s = placed[v.tower];
    float3 face = s.origin.xyz + s.out.xyz * (float(v.depth) * max(rise, 0.25));
    float facing = dot(a.way, s.out.xyz);
    t = abs(facing) < 1e-6 ? -1 : dot(face - a.from, s.out.xyz) / facing;
    float3 off = a.from + a.way * t - face;
    return s.topLeft.xy + float2(dot(off, s.right.xyz), dot(off, s.down.xyz)) / s.origin.w;
}

/// How far along the aim it meets row `r` (Nowhere's float when it doesn't).
float distanceTo(uint r)
{
    if (r == 0 || r >= census[0])
        return asfloat(Nowhere);
    float t;
    float2 p = crossing(aim[0], r, t);
    if (!(t > 0))
        return asfloat(Nowhere);
    return rowHolds(wallRows(), r, p) ? t : asfloat(Nowhere);
}

/// A thread a tower: collects the towers whose 3D bounding slab the aim ray intersects.
system hitFindTowers after aimAt each t in towerCullPages groups of 64
{
    if (t >= census[1])
        return;
    Aim a = aim[0];
    Placed s = placed[t];
    float2 standing = laidBoxes[towerStart[t]].size() * s.origin.w;
    float maxZ = float(branches[t].y + 2) * max(rise, 0.25);

    float3 rel = a.from - s.origin.xyz;
    float3 o = float3(dot(rel, s.right.xyz), dot(rel, s.down.xyz), dot(rel, s.out.xyz));
    float3 d = float3(dot(a.way, s.right.xyz), dot(a.way, s.down.xyz), dot(a.way, s.out.xyz));
    float3 bmin = float3(-4.0, -4.0, -1.0);
    float3 bmax = float3(standing.x + 4.0, standing.y + 4.0, maxZ + 1.0);

    float tMin = 0.0, tMax = 1e30;
    for (uint axis = 0; axis < 3; axis++)
    {
        float da = axis == 0 ? d.x : axis == 1 ? d.y : d.z;
        float oa = axis == 0 ? o.x : axis == 1 ? o.y : o.z;
        float lo = axis == 0 ? bmin.x : axis == 1 ? bmin.y : bmin.z;
        float hi = axis == 0 ? bmax.x : axis == 1 ? bmax.y : bmax.z;
        if (abs(da) < 1e-6)
        {
            if (oa < lo || oa > hi)
                return;
        }
        else
        {
            float inv = 1.0 / da;
            float t0 = (lo - oa) * inv;
            float t1 = (hi - oa) * inv;
            tMin = max(tMin, min(t0, t1));
            tMax = min(tMax, max(t0, t1));
        }
    }
    if (tMax < tMin)
        return;
    uint slot;
    InterlockedAdd(hitTowerCount[0], 1, slot);
    if (slot < 64)
        hitTowers[slot] = t;
}

/// Tests only the rows of towers the aim ray intersected: the least distance the aim meets any row at.
system hitWall after hitFindTowers each thread < 4096 in groups of 64
{
    uint nTowers = min(hitTowerCount[0], 64u);
    for (uint ti = 0; ti < nTowers; ti++)
    {
        uint t = hitTowers[ti];
        uint start = towerStart[t], count = towerRows[t];
        for (uint i = thread; i < count; i += 4096)
        {
            uint d = asuint(distanceTo(start + i));
            if (d < Nowhere)
                InterlockedMin(picked[0], d);
        }
    }
}

/// Finds the row met at that least distance among the intersected towers.
system hitNearest after hitWall each thread < 4096 in groups of 64
{
    uint best = picked[0];
    if (best >= Nowhere)
        return;
    uint nTowers = min(hitTowerCount[0], 64u);
    for (uint ti = 0; ti < nTowers; ti++)
    {
        uint t = hitTowers[ti];
        uint start = towerStart[t], count = towerRows[t];
        for (uint i = thread; i < count; i += 4096)
        {
            uint r = start + i;
            if (asuint(distanceTo(r)) == best)
                picked[1] = r;
        }
    }
}

/// The row hit this frame, or ~0.
uint pickedRow() => picked[1];
