// Hit-testing, every frame, through ui.spatial: a thread a tower culls against each tower's 3D slab, then the
// intersected towers' rows are tested against the aim ray in their own plane. The nearest along the aim wins.

list Aim aim[1];
/// This frame's hit: the least distance along the aim (a float's bits), then the row at it (NoRow: nothing).
list uint picked[2];
list uint hitTowers[64];
list uint hitTowerCount[1];

Pick wallPick() => Pick(picked);

/// One thread: where the aim starts and which way it goes; nothing hit yet.
system aimAt after walk once
{
    Screen s = view[0];
    Grab g = grab;
    float2 pixel = g.aimPixel(s, g.kind == uint(Kind.Meter));
    if (g.active != 0)
        grab = g;
    aim[0] = Aim.fromScreen(s, eyeOn(s.size), pixel);
    wallPick().clear();
    hitTowerCount[0] = 0;
}

/// How far along the aim it meets row `r` (asfloat(NoHit) when it doesn't).
float distanceTo(uint r)
{
    if (r == 0 || r >= census[0])
        return asfloat(NoHit);
    Shows v = shows[r];
    return rowHitDistance(wallRows(), r, placed[v.tower], depthOut(v.depth), aim[0].ray);
}

/// A thread a tower: collects the towers whose 3D bounding slab the aim ray intersects.
system hitFindTowers after aimAt each t in towerCullPages groups of 64
{
    if (t >= census[1])
        return;
    UiPlane s = placed[t];
    float2 standing = laidBoxes[towerStart[t]].size() * s.origin.w;
    if (!s.hitsSlab(aim[0].ray, standing, depthOut(branches[t].y + 2)))
        return;
    uint slot;
    InterlockedAdd(hitTowerCount[0], 1, slot);
    if (slot < 64)
        hitTowers[slot] = t;
}

/// Tests only the rows of towers the aim ray intersected: the least distance the aim meets any row at.
system hitWall after hitFindTowers each thread < 4096 in groups of 64
{
    Pick pick = wallPick();
    uint nTowers = min(hitTowerCount[0], 64u);
    for (uint ti = 0; ti < nTowers; ti++)
    {
        uint t = hitTowers[ti];
        uint start = towerStart[t], count = towerRows[t];
        for (uint i = thread; i < count; i += 4096)
            pick.test(distanceTo(start + i));
    }
}

/// Finds the row met at that least distance among the intersected towers.
system hitNearest after hitWall each thread < 4096 in groups of 64
{
    Pick pick = wallPick();
    if (!pick.hasHit())
        return;
    uint nTowers = min(hitTowerCount[0], 64u);
    for (uint ti = 0; ti < nTowers; ti++)
    {
        uint t = hitTowers[ti];
        uint start = towerStart[t], count = towerRows[t];
        for (uint i = thread; i < count; i += 4096)
        {
            uint r = start + i;
            pick.claim(r, distanceTo(r));
        }
    }
}

/// The row hit this frame, or NoRow.
uint pickedRow() => wallPick().row();
