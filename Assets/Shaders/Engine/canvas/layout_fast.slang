// The fast layout (layout.slang holds what both paths share): one workgroup of 512 threads lays out, places and
// hit-tests every drawn tree in groupshared memory, when they are small enough (graph.slang). Each step a barrier:
//
//   load      a thread a row: every input at once (readRow); the parents, child order, levels and tree pointers.
//   fetch     a thread a child (a place in childOrder, its parent named by childEntries): issues the reads its own
//             placing needs (position, flex, anchor, list, its parent's scroll), which land while the fit runs.
//   fit       every row that fits its content, by tree contraction (fit.slang): a few rounds however deep the tree.
//   measure   a thread a child: what its parent's stack gives it that its parent's size can't change (its room along
//             the stack, its grow), and a segmented scan of those over each parent's children: the room and grow
//             before each child, and every parent's sums.
//   place     top down, a level at a time: each child places itself from its parent's box and world in one step
//             (before = start + room before + each * grow before), so a level costs a few groupshared reads. A parent
//             whose shares aren't linear in its size (a grow cap, or lists beside growing children) is walked by a
//             warp instead (walkParent).
//   hit       each child (and top row) tests the pointer against what it laid itself, from registers.
//
// A barrier waits for the writes to memory its threads have made, so between the load and the end nothing goes out to
// memory: each thread keeps what it laid in registers and writes it at the end (finish), with no barrier after.
// Nothing written is read back.
//
// What a level costs is what decides the pass: a level waits on the one above, so its chain of reads, not its
// width, is the time (Docs/render-graph.md "What decides a walk's cost").

static const uint FastWalkers = 512;
static const uint FastRows = 512;
static const uint FastParents = 256;
static const uint FastLevels = 32;
static const uint FastLevelWidth = 44;
/// The most waves in the group, at the narrowest wave (32).
static const uint FastWaves = FastWalkers / 32;
/// sLevelParents[].y: the parent is walked by a warp (walkParent), not placed by its children.
static const uint Walked = 1u << 31;

// Groupshared: 31,176 bytes (with fit.slang's), inside the 32 KB every card we run on gives a workgroup.
groupshared float2 sAsked[FastRows];                    // 4,096 (asked; once settled, its world's origin)
groupshared float4 sBox[FastRows];                      // 8,192 (given box; once settled, its laid box)
groupshared uint sFlags[FastRows];                      // 2,048 (Flag*, see layout.slang)
groupshared uint sChildOrder[FastRows / 2];             // 1,024 (two uint16 a uint)
groupshared uint sLevelStarts[FastLevels];              //   128
groupshared uint2 sLevelParents[FastParents];           // 2,048 (row | first << 16, orderStart | count << 16 | Walked)
groupshared float4 sParentContainer[FastParents];       // 4,096
groupshared float2 sParentSums[FastParents];            // 2,048 (room + spacing, grow, over its children)
groupshared uint sParentCounts[FastParents];            // 1,024 (children taking room | listed << 10 | capped << 20)
groupshared float4 sTree[MostTrees];                    // 1,024 (pointer xy, first row)
groupshared uint4 sLevelWorld[2 * FastLevelWidth * 3];  // 4,224 (the parents' worlds, ping-ponged by level; the fit's)
groupshared float2 sScanTail[FastWaves];                //   128
groupshared uint sScanBegun[FastWaves];                 //    64
groupshared uint sWalkedLevels;                         //     4

uint readSChildOrder(uint idx) { return (sChildOrder[idx >> 1] >> ((idx & 1) * 16)) & 0xFFFF; }

Container unpackSContainer(float4 packed)
{
    uint bits = asuint(packed.w);
    Container c;
    c.flags = bits & 0xFF;
    c.main = (bits >> 8) & 3;
    c.cross = (bits >> 10) & 3;
    c.columns = 0;
    c.padding = packed.x;
    c.spacing = packed.y;
    c.rowSpacing = 0;
    c.skew = packed.z;
    return c;
}

void storeSLevelWorld(uint layer, uint localIdx, World w)
{
    uint b = (layer * FastLevelWidth + localIdx) * 3;
    sLevelWorld[b + 0] = asuint(w.place.basis);
    sLevelWorld[b + 1] = uint4(asuint(w.place.origin), asuint(w.fade), w.inner.state);
    sLevelWorld[b + 2] = asuint(w.inner.rect);
}

World loadSLevelWorld(uint layer, uint localIdx)
{
    uint b = (layer * FastLevelWidth + localIdx) * 3;
    float4 w0 = asfloat(sLevelWorld[b + 0]);
    float4 w1 = asfloat(sLevelWorld[b + 1]);
    float4 w2 = asfloat(sLevelWorld[b + 2]);
    World w;
    w.place.basis = w0;
    w.place.origin = w1.xy;
    w.fade = w1.z;
    w.cut = Cut();
    w.inner.state = asuint(w1.w);
    w.inner.rect = w2;
    return w;
}

Rectangle boxFrom4(float4 v)
{
    Rectangle b;
    b.min = v.xy;
    b.max = v.zw;
    return b;
}

/// What turns, scales or fades a row on top of its place: read only for a row flagged FlagHasTransform.
struct Pose
{
    GroupPose group;
    TweenPose tween;
    float turn;
    float opacity;
};

Pose readPose(uint row, uint f)
{
    Pose pose = (Pose)0;
    if ((f & FlagHasTransform) != 0)
    {
        pose.group = groupPoses[row];
        pose.tween = tweenPoses[row];
        pose.turn = turns[row];
        pose.opacity = opacities[row];
    }
    return pose;
}

/// Settles a row's laid box and works out its world in groupshared memory, keeping the world for its children if it
/// has any. Writing it out is the caller's (finish): a barrier waits for a thread's writes to memory, so a level's
/// placing writes nothing there.
World settleFast(World above, uint row, uint f, uint nextLayer, Rectangle box, float2 at, Pose pose)
{
    sBox[row] = float4(box.min, box.max);

    World world;
    if ((f & FlagHasTransform) == 0)
    {
        world.place = Affine(above.place.basis, above.place.apply(at));
        world.fade = above.fade;
    }
    else
    {
        Affine localPlace = slid(at).then(pose.group.affine()).then(turned(pose.turn)).then(pose.tween.around(box.centre()));
        world.place = above.place.then(localPlace);
        world.fade = above.fade * (pose.opacity * pose.tween.fade());
    }
    world.cut = above.inner;
    world.inner = (f & FlagClips) != 0 ? world.cut.meet(world.place.bounds(box)) : world.cut;

    uint localIdx = (f >> 16) & 0x3F;
    if (localIdx != 0)
        storeSLevelWorld(nextLayer, localIdx - 1, world);

    return world;
}

/// A settled row out to memory (its laid box, position and world), its PointerIn, and the hit test: the pointer in its
/// tree's space taken into its box, and the topmost row taking input under it kept per tree in `hits`.
void finish(uint row, uint f, Rectangle box, float2 at, World world)
{
    laidBoxes[row] = box;
    laidPositions[row] = at;
    worlds[row] = LaidWorld(world);

    uint tree = f >> 24;
    float4 mount = tree < MostTrees ? sTree[tree] : float4(trees[owners[row]].origin.zw, 0, 0);
    float2 p = mount.xy;
    float2 size = max(box.size(), float2(1e-6, 1e-6));
    float2 localP, perX, perY;
    if (all(world.place.basis == float4(1, 0, 0, 1)))
    {
        localP = p - world.place.origin;
        perX = float2(1.0 / size.x, 0.0);
        perY = float2(0.0, 1.0 / size.y);
    }
    else
    {
        float2 x = world.place.basis.xy, y = world.place.basis.zw;
        float det = x.x * y.y - x.y * y.x;
        if (abs(det) < 1e-12)
        {
            localP = float2(1e30, 1e30);
            perX = float2(0, 0);
            perY = float2(0, 0);
        }
        else
        {
            float invDet = 1.0 / det;
            float2 d = p - world.place.origin;
            localP = float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) * invDet;
            perX = float2(y.y, -x.y) * (invDet / size);
            perY = float2(-y.x, x.x) * (invDet / size);
        }
    }

    PointerIn pointing;
    pointing.atAndPerX = float4((localP - box.min) / size, perX);
    pointing.perYAndCut = float4(perY, float(world.cut.state), (f & FlagHidden) != 0 ? 1 : 0);
    pointing.left = world.cut.rect;
    pointerIns[row] = pointing;

    if ((f & (FlagHidden | FlagTakesInput)) == FlagTakesInput && tree < MostTrees && world.cut.keeps(p) && box.holds(localP))
    {
        uint slot = row - asuint(mount.z);
        uint bid = ((min(ranks[row], 0xFFFEu) + 1) << 16) | (slot & 0xFFFFu);
        InterlockedMax(hits[tree].x, bid);
    }
}

void settleAndPlaceFast(World above, uint row, uint f, uint nextLayer, Rectangle box, float2 at)
{
    finish(row, f, box, at, settleFast(above, row, f, nextLayer, box, at, readPose(row, f)));
}

/// Where a row no stack places sits: its own box (or its fitted size) at its position, or at its anchor.
void ownPlace(Rectangle given, float2 fit, float2 position, uint f, Anchor anchor, Rectangle parentBox, out Rectangle own, out float2 at)
{
    own = (f & FlagFits) != 0 ? centred(fit) : given;
    if (anchor.exists())
    {
        at = anchored(anchor, own, parentBox);
        return;
    }
    at = position;
    if ((f & FlagKeepsTop) != 0)
        at.y += given.min.y - own.min.y;
    if ((f & FlagKeepsLeft) != 0)
        at.x += given.min.x - own.min.x;
}

/// A viewport's first child hangs from its top, scrolled.
float scrolledY(Rectangle parentBox, Rectangle own, float offset)
{
    float room = parentBox.size().y, height = own.size().y;
    return -room * 0.5 + height * 0.5 - clamp(offset, 0, max(0, height - room));
}

/// One child as a walked stack sees it, read from groupshared memory and the flags.
Kid readKidFast(Container stack, float2 inside, uint row)
{
    Kid kid = emptyKid();
    kid.row = row;
    uint cf = sFlags[row];
    kid.flags = cf;
    if ((cf & FlagIgnores) != 0)
        return kid;
    kid.takes = 1;

    float2 size = sAsked[row];
    if (stack.cross == AlignStretch || (cf & FlagFlexStretches) != 0)
        size = stack.size(stack.along(size), stack.across(inside));
    if ((cf & (FlagFlexClamped | FlagFlexGrows)) != 0)
    {
        Flex flex = flexes[row];
        size = flex.clamp(size);
        kid.most = stack.along(flex.max);
        if (flex.grow > 0 && !(kid.most > 0 && stack.along(size) >= kid.most))
            kid.grow = flex.grow;
    }
    else if ((cf & FlagHasFlex) != 0)
    {
        size = max(size, float2(0, 0));
    }

    kid.size = size;
    if ((cf & FlagHasDropdown) != 0)
        kid.list = dropdownLists[row];
    return kid;
}

/// Places a walked parent's children (Walked: a grow cap, or lists beside growing children), a wave of them at a time,
/// with the share each grower gets settled round by round as caps are hit.
void walkParent(uint at, uint startAt, uint curLayer, uint lane, uint waveSize)
{
    uint2 p = sLevelParents[at];
    uint row = p.x & 0xFFFF, first = p.x >> 16, orderStart = p.y & 0xFFFF, childCount = (p.y >> 16) & 0x3FF;
    uint nextLayer = curLayer ^ 1;
    Rectangle parentBox = boxFrom4(sBox[row]);
    World above = loadSLevelWorld(curLayer, at - startAt);
    bool hasScroll = (sFlags[row] & FlagHasScroll) != 0;
    Container stack = unpackSContainer(sParentContainer[at]);
    float2 inside = parentBox.size() - stack.padding * 2;

    uint count = 0;
    float used = 0, weights = 0;
    bool listed = false;
    for (uint base = 0; base < childCount; base += waveSize)
    {
        uint k = base + lane;
        bool active = k < childCount;
        Kid kid = active ? readKidFast(stack, inside, first + readSChildOrder(orderStart + k)) : emptyKid();
        bool takes = active && kid.takes != 0;
        count += WaveActiveCountBits(takes);
        used += WaveActiveSum(takes ? kid.room(stack, stack.along(kid.size)) : 0.0);
        weights += WaveActiveSum(kid.grow);
        listed = listed || WaveActiveAnyTrue(any(kid.list != 0));
    }

    float gaps = count > 1 ? stack.spacing * (count - 1) : 0;
    used += gaps;

    float spare = stack.along(inside) - used, free = spare, each = 0;
    if (weights > 0 && spare > 0.001)
    {
        float left = weights;
        each = free / left;
        for (uint round = 0; round < 64; round++)
        {
            float taken = 0, stopped = 0;
            for (uint base = 0; base < childCount; base += waveSize)
            {
                uint k = base + lane;
                bool active = k < childCount;
                Kid kid = active ? readKidFast(stack, inside, first + readSChildOrder(orderStart + k)) : emptyKid();
                bool hit = kid.grow > 0 && kid.most > 0 && stack.along(kid.size) + each * kid.grow >= kid.most;
                taken += WaveActiveSum(hit ? (kid.most - stack.along(kid.size)) : 0.0);
                stopped += WaveActiveSum(hit ? kid.grow : 0.0);
            }

            free = spare - taken;
            float rest = weights - stopped;
            if (rest == left)
                break;
            left = rest;
            if (left <= 0 || free <= 0.001)
                break;
            each = free / left;
        }

        if (left <= 0)
            spare -= max(free, 0);
    }

    float total = used;
    if (each > 0)
        total += spare;
    if (each > 0 && listed)
    {
        total = gaps;
        for (uint base = 0; base < childCount; base += waveSize)
        {
            uint k = base + lane;
            bool active = k < childCount;
            Kid kid = active ? readKidFast(stack, inside, first + readSChildOrder(orderStart + k)) : emptyKid();
            bool takes = active && kid.takes != 0;
            total += WaveActiveSum(takes ? kid.room(stack, kid.grown(stack, each)) : 0.0);
        }
    }

    float carry = start(stack, parentBox, total);
    for (uint base = 0; base < childCount; base += waveSize)
    {
        uint k = base + lane;
        bool active = k < childCount;
        Kid kid = active ? readKidFast(stack, inside, first + readSChildOrder(orderStart + k)) : emptyKid();
        bool takes = active && kid.takes != 0;
        float along = takes ? kid.grown(stack, each) : 0.0;
        float room = takes ? kid.room(stack, along) : 0.0;
        float step = takes ? (room + stack.spacing) : 0.0;
        float before = carry + WavePrefixSum(step);
        carry += WaveActiveSum(step);
        if (!active)
            continue;

        Rectangle own;
        float2 atPos;
        if (!takes)
        {
            Anchor anchor = (kid.flags & FlagHasAnchor) != 0 ? anchors[kid.row] : (Anchor)0;
            ownPlace(boxFrom4(sBox[kid.row]), sAsked[kid.row], positions[kid.row], kid.flags, anchor, parentBox, own, atPos);
        }
        else
        {
            float2 size = stack.size(along, stack.across(kid.size));
            atPos = stack.size(before + along * 0.5, crossOffset(stack, parentBox, stack.across(size)));
            if (stack.skew != 0 && !stack.isHorizontal())
                atPos.x -= tan(stack.skew) * atPos.y;
            own = centred(size);
        }
        if (k == 0 && hasScroll)
            atPos.y = scrolledY(parentBox, own, scrolls[row].offset);
        settleAndPlaceFast(above, kid.row, kid.flags, nextLayer, own, atPos);
    }
}

[Pass(512, groups: 1)]
void layOutFast(uint thread)
{
    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    uint warp = thread / waveSize;
    uint warps = FastWalkers / waveSize;

    // ---- Load: clear the frame's hits and chunk count (the writes go out while the reads come in); every row's
    // inputs, parents and trees, all at once; and which parent each place in childOrder has.
    if (thread < MostTrees)
        hits[thread] = uint4(0, NoSlot, 0, hitFrame);
    if (thread == 0)
    {
        chunkCount[0] = 0;
        sWalkedLevels = 0;
        sFitLeft = 0;
    }
    if (thread < FastParents)
    {
        sParentCounts[thread] = 0;
        sFitState[thread] = 0;
        sLevelWorld[thread] = uint4(0, 0, 0, 0);
    }
    uint mark = thread < rowCount ? childEntries[thread] : 0;

    if (thread < rowCount)
    {
        RowIn row = readRow(thread);
        sAsked[thread] = row.asked;
        sBox[thread] = row.box;
        sFlags[thread] = row.flags;
    }

    uint childPairs = (rowCount + 1) >> 1;
    if (thread < childPairs)
    {
        uint a = childOrder[thread * 2];
        uint b = (thread * 2 + 1 < rowCount) ? childOrder[thread * 2 + 1] : 0;
        sChildOrder[thread] = (a & 0xFFFF) | (b << 16);
    }

    if (thread < rowLevels + 2)
        sLevelStarts[thread] = levelStarts[thread];

    if (thread < min(treeCount, MostTrees))
    {
        TreeMount mount = trees[thread];
        sTree[thread] = float4(mount.origin.zw, asfloat(mount.bases.x), 0);
    }

    uint tagRow = 0, tagLocal = 0;
    if (thread < parentCount)
    {
        LevelParent parent = levelParents[thread];
        uint4 e = parent.range;
        tagRow = e.x;
        tagLocal = (e.w >> 20) & 0x3F;
        sLevelParents[thread] = uint2(e.x | (e.y << 16), e.z | ((e.w & 0xFFFFF) << 16));
        sParentContainer[thread] = parent.container;
    }

    GroupMemoryBarrierWithGroupSync();

    // Each parent row learns its index in its level.
    if (tagLocal != 0)
        sFlags[tagRow] |= tagLocal << 16;

    GroupMemoryBarrierWithGroupSync();

    // ---- Fetch: this thread is the child at place `thread` in childOrder, if any parent has one there. It asks for
    // what only its own placing reads now, so the trip to memory overlaps the fit.
    bool child = mark != 0;
    uint entry = child ? (mark & 0xFFFF) - 1 : 0;
    uint myLevel = mark >> 16;
    uint2 mine = child ? sLevelParents[entry] : uint2(0, 0);
    uint prow = mine.x & 0xFFFF;
    uint j = thread - (mine.y & 0xFFFF);
    uint siblings = (mine.y >> 16) & 0x3FF;
    uint cRow = child ? (mine.x >> 16) + readSChildOrder(thread) : 0;
    uint cf = child ? sFlags[cRow] : 0;
    uint pf = child ? sFlags[prow] : 0;

    float2 position = float2(0, 0);
    Flex flex = (Flex)0;
    Anchor anchor = (Anchor)0;
    float2 list = float2(0, 0);
    float scrollOffset = 0;
    if (child)
    {
        position = positions[cRow];
        if ((cf & FlagHasFlex) != 0)
            flex = flexes[cRow];
        if ((cf & FlagHasAnchor) != 0)
            anchor = anchors[cRow];
        if ((cf & FlagHasDropdown) != 0)
            list = dropdownLists[cRow];
        if (j == 0 && (pf & FlagHasScroll) != 0)
            scrollOffset = scrolls[prow].offset;
    }

    // The rows under no other tree row: a thread each.
    uint topAt = sLevelStarts[rowLevels] + thread;
    bool isTop = topAt < sLevelStarts[rowLevels + 1];
    uint topRow = isTop ? sLevelParents[topAt].x & 0xFFFF : 0;
    float2 topPosition = isTop ? positions[topRow] : float2(0, 0);
    Pose topPose = isTop ? readPose(topRow, sFlags[topRow]) : (Pose)0;

    // ---- Fit (fit.slang): this thread works its child's row if it fits its content; a child taking room in a
    // parent that fits adds itself in once its size is known.
    uint fitAt = (cf >> 16) & 0x3F;
    bool node = child && fitAt != 0 && (cf & FlagFits) != 0;
    uint own = node ? sLevelStarts[myLevel + 1] + fitAt - 1 : 0;
    bool feeds = child && (pf & FlagFits) != 0 && (cf & FlagIgnores) == 0;
    if (fitLevelsMask != 0)
    {
        uint waited = 1 + ((own + 1) << FitOnShift);
        if (feeds && node)
            InterlockedAdd(sFitState[entry], waited);
        else if (feeds)
            fitPush(entry, sAsked[cRow], list, 0);
        GroupMemoryBarrierWithGroupSync();

        for (uint step = 0; step <= FastLevels; step++)
        {
            // Settle with every child known; with one left, wait on it.
            uint state = node ? sFitState[own] : FitDone;
            bool settled = false;
            float2 fit = float2(0, 0);
            if ((state & FitDone) == 0)
            {
                uint waiting = state & FitWaiting;
                if (waiting == 0)
                {
                    fit = fitSettle(own, cRow, cf);
                    sAsked[cRow] = fit;
                    state |= FitDone;
                    sFitState[own] = state;
                    settled = true;
                }
                else
                {
                    if (waiting == 1 && (state & FitHasFn) == 0)
                    {
                        uint on = ((state >> FitOnShift) & FitOnMask) - 1;
                        float3 fx, fy;
                        fitWaitOn(own, cRow, cf, sLevelParents[on].x & 0xFFFF, fx, fy);
                        storeFitFn(own, fx, fy);
                        state = 1 | FitHasFn | (on << FitOnShift);
                        sFitState[own] = state;
                    }
                    InterlockedAdd(sFitLeft, 1);
                }
            }
            GroupMemoryBarrierWithGroupSync();
            if (sFitLeft == 0)
                break;

            // Jump: the row waited on is known (apply), or waits on one itself (compose).
            bool jumped = false;
            float3 jx = float3(0, 0, 0), jy = float3(0, 0, 0);
            uint jumpOn = 0;
            if ((state & (FitDone | FitHasFn)) == FitHasFn)
            {
                uint on = (state >> FitOnShift) & FitOnMask;
                uint onState = sFitState[on];
                float3 fx, fy;
                loadFitFn(own, fx, fy);
                if ((onState & FitDone) != 0)
                {
                    float2 known = sAsked[sLevelParents[on].x & 0xFFFF];
                    fit = float2(fitApply(fx, known.x), fitApply(fy, known.y));
                    settled = true;
                    state |= FitDone;
                }
                else if ((onState & FitHasFn) != 0)
                {
                    float3 ix, iy;
                    loadFitFn(on, ix, iy);
                    jx = fitCompose(fx, ix);
                    jy = fitCompose(fy, iy);
                    jumpOn = (onState >> FitOnShift) & FitOnMask;
                    jumped = true;
                }
            }
            GroupMemoryBarrierWithGroupSync();
            if (thread == 0)
                sFitLeft = 0;
            if (jumped)
            {
                storeFitFn(own, jx, jy);
                sFitState[own] = (state & ~(FitOnMask << FitOnShift)) | (jumpOn << FitOnShift);
            }
            if (settled)
            {
                sAsked[cRow] = fit;
                sFitState[own] = state;
                if (feeds && (sFitState[entry] & FitHasFn) == 0)
                    fitPush(entry, fit, list, waited);
            }
            GroupMemoryBarrierWithGroupSync();
        }
    }

    // ---- Measure: what this child's parent's stack gives it before the parent's size is known.
    Container stack = child ? unpackSContainer(sParentContainer[entry]) : (Container)0;
    bool takes = child && (pf & FlagIsContainer) != 0 && (cf & FlagIgnores) == 0;
    float2 kidAsked = child ? sAsked[cRow] : float2(0, 0);
    Rectangle given = boxFrom4(child ? sBox[cRow] : float4(0, 0, 0, 0));

    float2 size = kidAsked;
    float most = 0, grow = 0;
    if ((cf & FlagFlexClamped) != 0)
    {
        size = flex.clamp(size);
        most = stack.along(flex.max);
    }
    else if ((cf & FlagHasFlex) != 0)
    {
        size = max(size, float2(0, 0));
    }
    if ((cf & FlagFlexGrows) != 0 && !(most > 0 && stack.along(size) >= most))
        grow = flex.grow;
    if (!takes)
    {
        list = float2(0, 0);
        grow = 0;
    }
    float baseAlong = stack.along(size);
    bool listed = any(list != 0);
    float2 mineSums = takes ? float2(stack.along(roomFor(list, size, stack)) + stack.spacing, grow) : float2(0, 0);
    if (takes)
        InterlockedAdd(sParentCounts[entry], 1 | (listed ? 1u << 10 : 0) | (grow > 0 && most > 0 ? 1u << 20 : 0));

    // Summed over each parent's children, back to back in childOrder: the room and grow up to and including this
    // child. The `j` siblings before it are its segment, so a lane adds a lower one only `j` or fewer below it.
    float2 sums = mineSums;
    for (uint d = 1; d < waveSize; d <<= 1)
    {
        float2 below = WaveReadLaneAt(sums, lane >= d ? lane - d : lane);
        if (lane >= d && d <= j && child)
            sums += below;
    }
    if (lane == waveSize - 1)
    {
        sScanTail[warp] = sums;
        sScanBegun[warp] = !child || j <= lane ? 1 : 0;
    }
    GroupMemoryBarrierWithGroupSync();

    // A segment begun in an earlier wave carries that wave's tail, and the one before it until the one it began in.
    bool carried = !child || j <= lane;
    for (uint w = warp; !carried && w-- > 0;)
    {
        sums += sScanTail[w];
        carried = sScanBegun[w] != 0;
    }
    uint counts = child ? sParentCounts[entry] : 0;
    if (child && j == siblings - 1)
    {
        sParentSums[entry] = sums;
        bool capped = (counts >> 20) != 0;
        bool listedGrowing = ((counts >> 10) & 0x3FF) != 0 && sums.y > 0;
        if ((pf & FlagIsContainer) != 0 && (capped || listedGrowing))
        {
            sLevelParents[entry].y |= Walked;
            InterlockedOr(sWalkedLevels, 1u << myLevel);
        }
    }

    // Tops: settled in the tree's own space before level 0 reads them.
    Rectangle topBox = Rectangle();
    World topWorld = World();
    if (isTop)
    {
        uint f = sFlags[topRow];
        Rectangle topGiven = boxFrom4(sBox[topRow]);
        Rectangle box = (f & FlagFits) != 0 ? centred(sAsked[topRow]) : topGiven;
        if ((f & FlagKeepsTop) != 0)
            topPosition.y += topGiven.min.y - box.min.y;
        if ((f & FlagKeepsLeft) != 0)
            topPosition.x += topGiven.min.x - box.min.x;
        topWorld = settleFast(World(), topRow, f, 0, box, topPosition, topPose);
        topBox = box;
    }
    GroupMemoryBarrierWithGroupSync();

    float2 parentSums = child ? sParentSums[entry] : float2(0, 0);
    bool walked = (sLevelParents[entry].y & Walked) != 0;
    float roomBefore = sums.x - mineSums.x;
    float growBefore = sums.y - mineSums.y;
    float used = (counts & 0x3FF) != 0 ? parentSums.x - stack.spacing : 0;
    float weights = parentSums.y;
    bool stretched = stack.cross == AlignStretch || (cf & FlagFlexStretches) != 0;
    float skewing = stack.skew != 0 && !stack.isHorizontal() ? tan(stack.skew) : 0;

    // ---- Place: top down, every child of a level at once. Each keeps what it laid until the walk is done.
    Rectangle laidBox = Rectangle();
    float2 laidAt = float2(0, 0);
    World laidWorld = World();
    for (uint level = 0; level < rowLevels; level++)
    {
        uint startAt = sLevelStarts[level];
        uint curLayer = level & 1;
        if (child && myLevel == level && !walked)
        {
            Rectangle parentBox = boxFrom4(sBox[prow]);
            World above = loadSLevelWorld(curLayer, entry - startAt);
            Rectangle own;
            float2 at;
            if (!takes)
            {
                ownPlace(given, kidAsked, position, cf, anchor, parentBox, own, at);
            }
            else
            {
                float2 inside = parentBox.size() - stack.padding * 2;
                float spare = stack.along(inside) - used;
                float each = weights > 0 && spare > 0.001 ? spare / weights : 0;
                float total = each > 0 ? used + spare : used;
                float along = baseAlong + each * grow;
                float across = stack.across(size);
                if (stretched)
                {
                    across = stack.across(inside);
                    if ((cf & FlagFlexClamped) != 0)
                        across = Flex.held(across, stack.across(flex.min), stack.across(flex.max));
                    else if ((cf & FlagHasFlex) != 0)
                        across = max(across, 0);
                }
                float before = start(stack, parentBox, total) + roomBefore + each * growBefore;
                at = stack.size(before + along * 0.5, crossOffset(stack, parentBox, across));
                at.x -= skewing * at.y;
                own = centred(stack.size(along, across));
            }
            if (j == 0 && (pf & FlagHasScroll) != 0)
                at.y = scrolledY(parentBox, own, scrollOffset);
            laidWorld = settleFast(above, cRow, cf, curLayer ^ 1, own, at, readPose(cRow, cf));
            laidBox = own;
            laidAt = at;
        }
        if ((sWalkedLevels & (1u << level)) != 0)
        {
            uint endAt = sLevelStarts[level + 1];
            for (uint at = startAt + warp; at < endAt; at += warps)
                if ((sLevelParents[at].y & Walked) != 0)
                    walkParent(at, startAt, curLayer, lane, waveSize);
        }
        GroupMemoryBarrierWithGroupSync();
    }

    // ---- Hit: each row it laid out to memory, and tested against the pointer.
    if (child && !walked)
        finish(cRow, cf, laidBox, laidAt, laidWorld);
    if (isTop)
        finish(topRow, sFlags[topRow], topBox, topPosition, topWorld);

}
