// The fast layout (layout.xs holds what both paths share): one workgroup of 512 threads lays out, places and
// hit-tests every drawn tree in groupshared memory, when they are small enough (graph.xs). Each step a barrier:
//
//   load      a thread a row: every input at once (readRow); the parents, levels and tree pointers, and which row
//             each place in childOrder holds. Then each parent tags its row's flags with its entry (EntryShift), so a
//             child that is a parent finds its own entry without searching.
//   fetch     a thread a child (a place in childOrder, its parent named by childEntries): issues the reads its own
//             placing needs (position, flex, anchor, list, its own box, its parent's scroll), which land while the
//             fit runs.
//   fit       every row that fits its content, by tree contraction (fit.xs): a few rounds however deep the tree.
//   measure   a thread a child: what its parent's stack gives it that its parent's size can't change (its room along
//             the stack, its grow), and a segmented scan of those over each parent's children: the room and grow
//             before each child, and every parent's sums. Each child sums itself up as a KidPlace (everything its
//             place takes but its parent's laid box) and works out the turn, scale and fade it adds to its parent's
//             world. The top rows lay themselves out and go out to memory.
//   parents   top down, a level at a time, only the children that are parents themselves: each lays itself out from
//             its parent's laid box and kept world (layKid) and keeps its own for its children (sLaid, sKept). A level
//             is a few groupshared reads, a few dozen multiplies and a barrier. A parent whose shares aren't linear in
//             its size (a grow cap, or lists beside growing children) is walked by a warp first (walkParent).
//   finish    every child at once lays itself out the same way, writes what it laid and tests the pointer against it.
//
// A barrier waits for the writes to memory its threads have made, so nothing but the top rows goes out to memory
// before the end, and nothing written is read back.
//
// A level waits on the one above, so what one level's chain costs is what decides the pass (Docs/render-graph.md
// "What decides a walk's cost"): placeKid has no branches and no division, nothing a level does reads memory, and what
// a thread keeps across the levels is its KidPlace and pose. The walk's code is what makes the pass spill.

const uint FastWalkers = 512;
const uint FastRows = 512;
const uint FastParents = 255;
const uint FastLevels = 32;
/// The most waves in the group, at the narrowest wave (32).
const uint FastWaves = FastWalkers / 32;
/// sLevelParents[].y: the parent is walked by a warp (walkParent), not placed by its children.
const uint Walked = 1u << 31;
/// A row's flags, from bit 16: its levelParents entry + 1 when it has children.
const uint EntryShift = 16;
/// A thread's own entry when its child row has no children.
const uint NoEntry = 0xFFFF;

// Groupshared: 32,060 bytes (with fit.xs's), inside the 32 KB every card we run on gives a workgroup. The driver
// holds the pass to 64 registers and spills the rest into what's left of the 48 KB (XANADU_GPU_STATS=1).
groupshared float2 sAsked[FastRows];                // 4,096 (asked; fitted; a walked parent's child's spot)
groupshared uint sFlags[FastRows];                  // 2,048 (Flag*, see layout.xs)
groupshared uint sLevelStarts[FastLevels];          //   128
groupshared uint2 sLevelParents[FastParents];       // 2,040 (row | first << 16, orderStart | count << 16 | Walked)
/// packContainer; measured, (padding, the room its stack uses, 1 / its grow weights, bits); walked, `each` in z.
groupshared float4 sParentContainer[FastParents];   // 4,080
groupshared uint sParentCounts[FastParents];        // 1,020 (children taking room | listed << 10 | capped << 20)
groupshared float4 sTree[MostTrees];                // 1,024 (pointer xy, first row)
groupshared float4 sLaid[FastParents];              // 4,080 (each parent's laid box)
/// Each parent's world for its children, three apiece (storeKept): before the parents, the fit's sums and functions.
groupshared uint4 sKept[3 * FastParents];           // 12,240
groupshared float2 sScanTail[FastWaves];            //   128
groupshared uint sScanBegun[FastWaves];             //    64
groupshared uint sWalkedLevels;                     //     4

/// In a parent's kept world, beside its cut's state: it cuts its children to its box.
const uint ClipsKids = 4;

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

Rectangle boxFrom4(float4 v)
{
    Rectangle b;
    b.min = v.xy;
    b.max = v.zw;
    return b;
}

/// What a parent keeps for its children: its laid box, place, fade, the cut it was given and whether it clips. Its
/// children meet the cut with its box themselves (layKid), beside their own placing rather than after it.
void storeKept(uint e, Rectangle box, World w, uint f)
{
    sLaid[e] = float4(box.min, box.max);
    sKept[e * 3] = asuint(w.place.basis);
    sKept[e * 3 + 1] = uint4(asuint(w.place.origin), asuint(w.fade), w.cut.state | ((f & FlagClips) != 0 ? ClipsKids : 0));
    sKept[e * 3 + 2] = asuint(w.cut.rect);
}

/// Cut.meet with no branches.
Cut cutMeet(Cut c, float4 r)
{
    float4 m = float4(max(c.rect.xy, r.xy), min(c.rect.zw, r.zw));
    bool overlaps = all(float4(c.rect.xy, r.xy) < float4(r.zw, c.rect.zw));
    Cut met;
    met.rect = c.state == CutAway ? c.rect : c.state == Uncut ? r : m;
    met.state = c.state == CutAway ? CutAway : c.state == Uncut ? Cutting : overlaps ? Cutting : CutAway;
    return met;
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

/// What a row adds to its spot in its parent: its pose, turn and tweens about its box's centre (identity without a
/// transform), and the fade they add. A row's centre doesn't move with its parent's size, so this is known before the
/// walk.
Affine posed(Pose pose, uint f, float2 centre, out float fadeBy)
{
    fadeBy = 1;
    if ((f & FlagHasTransform) == 0)
        return Affine();
    fadeBy = pose.opacity * pose.tween.fade();
    return pose.group.affine().then(turned(pose.turn)).then(pose.tween.around(centre));
}

/// A row placed at `at` with its pose under a parent placed by `above`, faded by `fade`, cut by `cut`: its world. Its
/// own inner cut is finish's.
World worldUnder(Affine above, float fade, Cut cut, Affine pose, float fadeBy, float2 at)
{
    World world;
    world.place = above.then(Affine(pose.basis, at + pose.origin));
    world.fade = fade * fadeBy;
    world.cut = cut;
    world.inner = cut;
    return world;
}

/// A laid row out to memory (its laid box, position and world, with its inner cut), its PointerIn, and the hit test:
/// the pointer in its tree's space taken into its box, and the topmost row taking input under it kept per tree in
/// `hits`. `rank` is its ranks[] entry, read ahead for a row taking input.
void finish(uint row, uint f, Rectangle box, float2 at, World world, uint rank)
{
    world.inner = (f & FlagClips) != 0 ? cutMeet(world.cut, world.place.bounds(box)) : world.cut;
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
        uint bid = ((min(rank, 0xFFFEu) + 1) << 16) | (slot & 0xFFFFu);
        InterlockedMax(hits[tree].x, bid);
    }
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

/// KidPlace.bits.
const uint KidTakes = 1, KidStretched = 2, KidAnchored = 4, KidScrolled = 8, KidWalked = 16;

/// Everything a child's place takes but its parent's laid box, summed up before the walk (placeKid).
struct KidPlace
{
    /// Taken by its parent's stack: its base along, its grow, the room and the grow before it (a walked parent's
    /// child: the most it grows to in w). Otherwise its own box.
    float4 a;
    /// Taken: its across unstretched, the least and most a stretch gives it, and its parent's skew (tan). Otherwise the
    /// point of its parent's box it hangs from (KidAnchored) and its spot from there (from its parent's origin if not).
    float4 b;
    /// Its parent's scroll, on a viewport's first child (KidScrolled).
    float scroll;
    uint bits;
};

/// A child's laid box and spot from its parent's laid box and its parent's measured container (sParentContainer).
/// Branch free, so a warp of children of every kind takes one pass, and short, since a level waits on it: start,
/// crossOffset and Flex.held worked as selects, the grow share by a reciprocal. A walked parent's child takes its spot
/// from the walk and grows by the walk's share.
void placeKid(KidPlace k, float4 parentBox, float4 measured, uint row, out Rectangle own, out float2 at)
{
    uint bits = asuint(measured.w);
    bool horizontal = (bits & Horizontal) != 0;
    uint main = (bits >> 8) & 3, cross = (bits >> 10) & 3;
    bool walked = (k.bits & KidWalked) != 0;
    float pad = measured.x;
    float2 size = parentBox.zw - parentBox.xy;
    float length = horizontal ? size.x : size.y;
    float room = (horizontal ? size.y : size.x) - pad * 2;

    // Along: the spare room shared out by grow, when anything grows and there is any.
    float used = measured.y;
    float spare = length - pad * 2 - used;
    bool shares = measured.z > 0 && spare > 0.001;
    float each = walked ? measured.z : shares ? spare * measured.z : 0;
    float total = shares ? used + spare : used;
    float start = main == AlignStart ? -length * 0.5 + pad : main == AlignEnd ? length * 0.5 - pad - total : -total * 0.5;
    float along = k.a.x + each * k.a.y;
    along = walked && k.a.w > 0 && k.a.y > 0 && each > 0 ? min(along, k.a.w) : along;
    float middle = start + k.a.z + each * k.a.w + along * 0.5;

    // Across: its own, or the room inside held by its flex.
    float most = k.b.z > 0 ? min(room, k.b.z) : room;
    float across = (k.bits & KidStretched) != 0 ? max(most, k.b.y) : k.b.x;
    float offset = cross == AlignStart ? -room * 0.5 + across * 0.5 : cross == AlignEnd ? room * 0.5 - across * 0.5 : 0;

    float2 stacked = horizontal ? float2(middle, offset) : float2(offset, middle);
    stacked.x -= k.b.w * stacked.y;
    float2 half = (horizontal ? float2(along, across) : float2(across, along)) * 0.5;
    float2 hung = (k.bits & KidAnchored) != 0 ? parentBox.xy + size * k.b.xy + k.b.zw : k.b.zw;

    bool takes = (k.bits & KidTakes) != 0;
    own = boxFrom4(takes ? float4(-half, half) : k.a);
    at = takes ? stacked : hung;
    float height = own.max.y - own.min.y;
    float scrolled = -size.y * 0.5 + height * 0.5 - clamp(k.scroll, 0, max(0, height - size.y));
    at.y = (k.bits & KidScrolled) != 0 ? scrolled : at.y;
    if (walked)
        at = sAsked[row];
}

/// A child laid out under parent entry `e`, from what the parent kept: its box, spot and world.
void layKid(KidPlace k, uint e, uint row, Affine pose, float fadeBy, out Rectangle own, out float2 at, out World world)
{
    float4 parentBox = sLaid[e];
    uint4 w0 = sKept[e * 3], w1 = sKept[e * 3 + 1], w2 = sKept[e * 3 + 2];
    placeKid(k, parentBox, sParentContainer[e], row, own, at);
    Affine above = Affine(asfloat(w0), asfloat(w1.xy));
    Cut given = Cut(asfloat(w2), w1.w & 3);
    Cut cut = (w1.w & ClipsKids) != 0 ? cutMeet(given, above.bounds(parentBox)) : given;
    world = worldUnder(above, asfloat(w1.z), cut, pose, fadeBy, at);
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

/// Lays out a walked parent's children (Walked: a grow cap, or lists beside growing children), a wave of them at a
/// time, with the share each grower gets settled round by round as caps are hit. Each child's spot goes in sAsked and
/// the share in the parent's sParentContainer z, for the children to take up (KidWalked).
void walkParent(uint at, uint lane, uint waveSize)
{
    uint2 p = sLevelParents[at];
    uint row = p.x & 0xFFFF, first = p.x >> 16, orderStart = p.y & 0xFFFF, childCount = (p.y >> 16) & 0x3FF;
    Rectangle parentBox = boxFrom4(sLaid[at]);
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
        Kid kid = active ? readKidFast(stack, inside, first + (childOrder[orderStart + k] & 0xFFFF)) : emptyKid();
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
                Kid kid = active ? readKidFast(stack, inside, first + (childOrder[orderStart + k] & 0xFFFF)) : emptyKid();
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
            Kid kid = active ? readKidFast(stack, inside, first + (childOrder[orderStart + k] & 0xFFFF)) : emptyKid();
            bool takes = active && kid.takes != 0;
            total += WaveActiveSum(takes ? kid.room(stack, kid.grown(stack, each)) : 0.0);
        }
    }

    float carry = start(stack, parentBox, total);
    for (uint base = 0; base < childCount; base += waveSize)
    {
        uint k = base + lane;
        bool active = k < childCount;
        Kid kid = active ? readKidFast(stack, inside, first + (childOrder[orderStart + k] & 0xFFFF)) : emptyKid();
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
            ownPlace(boxes[kid.row], sAsked[kid.row], positions[kid.row], kid.flags, anchor, parentBox, own, atPos);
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
        sAsked[kid.row] = atPos;
    }
    if (lane == 0)
        sParentContainer[at].z = each;
}

system layOutFast when rowCount <= 512 && parentCount <= 255 && rowLevels < 31 && hasGrids == 0 each thread < 512 in groups of 512 reads childEntries, childOrder, levelStarts, trees, levelParents, positions, flexes, anchors, dropdownLists, scrolls, boxes, ranks, turns, groupPoses, tweenPoses, opacities, clips, takesInput, hidden, owners, containers, ignoresLayout writes hits, chunkCount, asked, rowFlags, laidBoxes, laidPositions, worlds, pointerIns
{
    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    uint warp = thread / waveSize;
    uint warps = FastWalkers / waveSize;

    // ---- Load: clear the frame's hits and chunk count (the writes go out while the reads come in); every row's
    // inputs, parents and trees, all at once; which parent each place in childOrder has, and which row.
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
        sKept[thread * 3] = uint4(0, 0, 0, 0);
    }
    uint mark = thread < rowCount ? childEntries[thread] : 0;
    uint order = thread < rowCount ? childOrder[thread] : 0;

    if (thread < rowCount)
    {
        RowIn row = readRow(canvasRows(), thread, MostTrees);
        sAsked[thread] = row.asked;
        sFlags[thread] = row.flags;
    }

    if (thread < rowLevels + 2)
        sLevelStarts[thread] = levelStarts[thread];

    if (thread < min(treeCount, MostTrees))
    {
        TreeMount mount = trees[thread];
        sTree[thread] = float4(mount.origin.zw, asfloat(mount.bases.x), 0);
    }

    uint tagRow = 0;
    bool tags = false;
    if (thread < parentCount)
    {
        LevelParent parent = levelParents[thread];
        uint4 e = parent.range;
        tagRow = e.x;
        tags = e.w != 0;
        sLevelParents[thread] = uint2(e.x | (e.y << 16), e.z | (e.w << 16));
        sParentContainer[thread] = parent.container;
    }

    GroupMemoryBarrierWithGroupSync();

    // Each row with children learns its entry.
    if (tags)
        sFlags[tagRow] |= (thread + 1) << EntryShift;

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
    uint cRow = child ? (mine.x >> 16) + (order & 0xFFFF) : 0;
    uint cf = child ? sFlags[cRow] : 0;
    uint pf = child ? sFlags[prow] : 0;
    bool takes = child && (pf & FlagIsContainer) != 0 && (cf & FlagIgnores) == 0;

    float2 position = float2(0, 0);
    Flex flex = (Flex)0;
    Anchor anchor = (Anchor)0;
    float2 list = float2(0, 0);
    float scrollOffset = 0;
    Rectangle given = Rectangle();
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
        if (!takes)
            given = boxes[cRow];
    }

    // The rows under no other tree row: a thread each.
    uint topAt = sLevelStarts[rowLevels] + thread;
    bool isTop = topAt < sLevelStarts[rowLevels + 1];
    uint topRow = isTop ? sLevelParents[topAt].x & 0xFFFF : 0;
    float2 topPosition = isTop ? positions[topRow] : float2(0, 0);
    Rectangle topGiven = isTop ? boxes[topRow] : Rectangle();

    // ---- Fit (fit.xs): this thread works its child's row if it fits its content; a child taking room in a
    // parent that fits adds itself in once its size is known.
    uint own = child && (cf >> EntryShift & 0xFF) != 0 ? (cf >> EntryShift & 0xFF) - 1 : NoEntry;
    bool node = own != NoEntry && (cf & FlagFits) != 0;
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
                    fit = fitSettle(own, cRow, cf, flex);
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
                        fitWaitOn(own, cRow, cf, flex, sLevelParents[on].x & 0xFFFF, fx, fy);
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

    // ---- Measure: what this child's parent's stack gives it before the parent's size is known. The rank a hit needs
    // is asked for first, to land while the scan runs.
    uint topF = isTop ? sFlags[topRow] : 0;
    uint rank = child && (cf & FlagTakesInput) != 0 ? ranks[cRow] : 0;
    uint topRank = isTop && (topF & FlagTakesInput) != 0 ? ranks[topRow] : 0;

    float4 packed = child ? sParentContainer[entry] : float4(0, 0, 0, 0);
    Container stack = unpackSContainer(packed);
    float2 kidAsked = child ? sAsked[cRow] : float2(0, 0);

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

    // The last child measures its parent: walked, or what its stack uses and one over its grow weights.
    if (child && j == siblings - 1)
    {
        uint counts = sParentCounts[entry];
        bool capped = (counts >> 20) != 0;
        bool listedGrowing = ((counts >> 10) & 0x3FF) != 0 && sums.y > 0;
        if ((pf & FlagIsContainer) != 0 && (capped || listedGrowing))
        {
            sLevelParents[entry].y |= Walked;
            InterlockedOr(sWalkedLevels, 1u << myLevel);
        }
        else
        {
            float used = (counts & 0x3FF) != 0 ? sums.x - stack.spacing : 0;
            sParentContainer[entry] = float4(stack.padding, used, sums.y > 0 ? 1 / sums.y : 0, packed.w);
        }
    }

    // This child summed up for placing (placeKid), and the pose it adds to its parent's world.
    KidPlace kid;
    kid.scroll = scrollOffset;
    kid.bits = j == 0 && (pf & FlagHasScroll) != 0 ? KidScrolled : 0;
    float2 centre = float2(0, 0);
    if (takes)
    {
        bool stretched = stack.cross == AlignStretch || (cf & FlagFlexStretches) != 0;
        float low = (cf & FlagFlexClamped) != 0 ? stack.across(flex.min) : (cf & FlagHasFlex) != 0 ? 0 : -Unbounded;
        float high = (cf & FlagFlexClamped) != 0 ? stack.across(flex.max) : 0;
        float skewing = stack.skew != 0 && !stack.isHorizontal() ? tan(stack.skew) : 0;
        kid.a = float4(baseAlong, grow, sums.x - mineSums.x, sums.y - mineSums.y);
        kid.b = float4(stack.across(size), low, high, skewing);
        kid.bits |= KidTakes | (stretched ? KidStretched : 0);
    }
    else
    {
        Rectangle ownBox = (cf & FlagFits) != 0 ? centred(kidAsked) : given;
        float2 spot = position;
        if ((cf & FlagKeepsTop) != 0)
            spot.y += given.min.y - ownBox.min.y;
        if ((cf & FlagKeepsLeft) != 0)
            spot.x += given.min.x - ownBox.min.x;
        float2 ownSize = ownBox.size();
        kid.a = float4(ownBox.min, ownBox.max);
        kid.b = anchor.exists() ? float4(anchor.point, -ownSize * anchor.pivot + ownSize * 0.5 + anchor.inset) : float4(0, 0, spot);
        kid.bits |= anchor.exists() ? KidAnchored : 0;
        centre = ownBox.centre();
    }
    float fadeBy;
    Affine kidPose = posed(child ? readPose(cRow, cf) : (Pose)0, cf, centre, fadeBy);

    // Tops: laid in the tree's own space before level 0 reads them, and out to memory.
    if (isTop)
    {
        Rectangle box = (topF & FlagFits) != 0 ? centred(sAsked[topRow]) : topGiven;
        if ((topF & FlagKeepsTop) != 0)
            topPosition.y += topGiven.min.y - box.min.y;
        if ((topF & FlagKeepsLeft) != 0)
            topPosition.x += topGiven.min.x - box.min.x;
        float topFade;
        Affine topPlace = posed(readPose(topRow, topF), topF, box.centre(), topFade);
        World topWorld = worldUnder(Affine(), 1, Cut(), topPlace, topFade, topPosition);
        uint topEntry = topF >> EntryShift & 0xFF;
        if (topEntry != 0)
            storeKept(topEntry - 1, box, topWorld, topF);
        finish(topRow, topF, box, topPosition, topWorld, topRank);
    }
    GroupMemoryBarrierWithGroupSync();

    if (child && (sLevelParents[entry].y & Walked) != 0)
    {
        kid.bits |= KidWalked;
        if (takes)
            kid.a.w = most;
    }
    uint walkedLevels = sWalkedLevels;

    // ---- Parents: top down, a level at a time, each child that is a parent itself laid out and kept for its own.
    // Walked parents are rare and their walk is long: a frame without one takes a loop with no walk in it.
    if (walkedLevels == 0)
    {
        for (uint level = 0; level + 1 < rowLevels; level++)
        {
            if (own != NoEntry && myLevel == level)
            {
                Rectangle laidBox;
                float2 laidAt;
                World laid;
                layKid(kid, entry, cRow, kidPose, fadeBy, laidBox, laidAt, laid);
                storeKept(own, laidBox, laid, cf);
            }
            GroupMemoryBarrierWithGroupSync();
        }
    }
    else
    {
        for (uint level = 0; level < rowLevels; level++)
        {
            if ((walkedLevels & (1u << level)) != 0)
            {
                uint endAt = sLevelStarts[level + 1];
                for (uint at = sLevelStarts[level] + warp; at < endAt; at += warps)
                    if ((sLevelParents[at].y & Walked) != 0)
                        walkParent(at, lane, waveSize);
                GroupMemoryBarrierWithGroupSync();
            }
            if (level + 1 == rowLevels)
                break;
            if (own != NoEntry && myLevel == level)
            {
                Rectangle laidBox;
                float2 laidAt;
                World laid;
                layKid(kid, entry, cRow, kidPose, fadeBy, laidBox, laidAt, laid);
                storeKept(own, laidBox, laid, cf);
            }
            GroupMemoryBarrierWithGroupSync();
        }
    }

    // ---- Finish: every child at once, from what its parent kept, out to memory and tested against the pointer.
    if (child)
    {
        Rectangle laidBox;
        float2 laidAt;
        World laid;
        layKid(kid, entry, cRow, kidPose, fadeBy, laidBox, laidAt, laid);
        finish(cRow, cf, laidBox, laidAt, laid, rank);
    }
}
