// Layout, world placement and hit-testing (Docs/render-graph.md "Layout on the GPU"):
//
//   layOutFast   (rowCount <= 512, parentCount <= 256, rowLevels < 31, maxChildren <= 32, maxLevelParents <= 44,
//                no grids) one workgroup of 512 threads (16 warps) in < 32 KB of groupshared memory:
//                  - clears hits and chunkCount
//                  - loads all row inputs, level headers, parents and tree pointers in one parallel step
//                  - bottom-up fit (deepest level first, skipping levels with no auto-sizing containers)
//                  - top rows + single top-down pass: arrange + compose + place, ping-ponging parent World
//                    transforms in groupshared memory with zero device memory barriers
//                  - parallel coalesced PointerIn + hit-testing across all settled rows (zero global World
//                    reads for uncut pure-translation rows).
//   layOutLarge  general fallback for larger trees, wide (> 32 child) containers, wide levels, or grids (followed by
//                compose, place, hitAndPoint).
//
// Writes `laidBoxes`, `laidPositions` (rows.slang) and, on the fast path, `worlds`, `hits` and `pointerIns`.

// ---- What the UI says about layout (UI/Systems/Rendering/UiMirrored.cs) -----------------------------------------

static const uint IsContainer = 1, Horizontal = 2, Grid = 4, AutoWidth = 8, AutoHeight = 16, KeepsTop = 32, KeepsLeft = 64;
static const uint AlignStart = 0, AlignCenter = 1, AlignEnd = 2, AlignStretch = 3;

/// UiContainer: how a container lays out its children.
struct Container
{
    uint flags;
    uint main;      // where children sit along its direction: AlignStart, AlignCenter, AlignEnd
    uint cross;     // and across it: those, or AlignStretch
    uint columns;   // a grid's, row by row; 0 stacks
    float padding;
    float spacing;  // between children; between a grid's columns
    float rowSpacing;
    float skew;

    bool exists() { return (flags & IsContainer) != 0; }
    bool isGrid() { return (flags & Grid) != 0; }
    bool isHorizontal() { return (flags & Horizontal) != 0; }
    bool fitsWidth() { return (flags & AutoWidth) != 0; }
    bool fitsHeight() { return (flags & AutoHeight) != 0; }
    bool keepsTop() { return (flags & KeepsTop) != 0; }
    bool keepsLeft() { return (flags & KeepsLeft) != 0; }

    float along(float2 size) { return isHorizontal() ? size.x : size.y; }
    float across(float2 size) { return isHorizontal() ? size.y : size.x; }
    float2 size(float along, float across) { return isHorizontal() ? float2(along, across) : float2(across, along); }
};

/// UiFlex: how a node sizes in its parent's stack.
struct Flex
{
    float2 natural;
    float2 min;
    float2 max;
    float grow;
    uint flags;

    bool exists() { return (flags & 1) != 0; }
    bool stretches() { return (flags & 2) != 0; }

    float2 clamp(float2 size) { return float2(held(size.x, min.x, max.x), held(size.y, min.y, max.y)); }

    static float held(float value, float least, float most)
    {
        if (most > 0 && value > most)
            value = most;
        return value < least ? least : value;
    }
};

/// UiAnchor: the point of its parent's box it sticks to.
struct Anchor
{
    float2 point;
    float2 pivot;
    float2 inset;
    uint flags;
    float unused;

    bool exists() { return flags != 0; }
};

/// ScrollOffset: a viewport, and how far down its content is scrolled.
struct Scroll
{
    float exists;
    float offset;
};

typealias DropdownList = float2;
typealias IgnoresLayout = uint;

[Host] List<Container> containers;
[Host] List<Flex> flexes;
[Host] List<Anchor> anchors;
[Host] List<DropdownList> dropdownLists;
[Host] List<Scroll> scrolls;
[Host] List<IgnoresLayout> ignoresLayout;

typealias Asked = float2;
List<Asked> asked;

/// Every drawn tree's parents level by level, then top rows: uint4(row, first, orderStart, childCount).
[Host] List<uint4> levelParents;
[Host] List<uint> levelStarts;

// ---- Shared math helpers ------------------------------------------------------------------------------------------

bool fitsContent(Container container) { return container.exists() && (container.fitsWidth() || container.fitsHeight()); }

float2 fitted(Container container, float2 size, float2 content)
{
    content += container.padding * 2;
    return float2(container.fitsWidth() ? content.x : size.x, container.fitsHeight() ? content.y : size.y);
}

float2 roomFor(DropdownList list, float2 size, Container stack)
{
    if (all(list == 0))
        return size;
    if (stack.isHorizontal())
        return float2(max(size.x, list.x), size.y);
    return float2(size.x, size.y + list.y + 4);
}

Rectangle centred(float2 size)
{
    Rectangle box;
    box.min = -size * 0.5;
    box.max = size * 0.5;
    return box;
}

float2 anchored(Anchor anchor, Rectangle own, Rectangle parentBox)
{
    float2 size = own.size();
    return parentBox.min + parentBox.size() * anchor.point - size * anchor.pivot + size * 0.5 + anchor.inset;
}

float start(Container stack, Rectangle box, float total)
{
    float length = stack.along(box.size());
    if (stack.main == AlignStart)
        return -length * 0.5 + stack.padding;
    if (stack.main == AlignEnd)
        return length * 0.5 - stack.padding - total;
    return -total * 0.5;
}

float crossOffset(Container stack, Rectangle box, float childAcross)
{
    float room = stack.across(box.size()) - stack.padding * 2;
    if (stack.cross == AlignStart)
        return -room * 0.5 + childAcross * 0.5;
    if (stack.cross == AlignEnd)
        return room * 0.5 - childAcross * 0.5;
    return 0;
}

// ===================================================================================================================
// Fast path: single-pass layout + compose + place + hitAndPoint in 32,512 B groupshared (< 32 KB)
// ===================================================================================================================

static const uint FastWalkers = 512;
static const uint FastRows = 512;
static const uint FastParents = 256;
static const uint FastLevels = 32;
static const uint FastLevelWidth = 44;

static const uint FlagIgnores       = 1 << 0;
static const uint FlagHasDropdown   = 1 << 1;
static const uint FlagHasFlex       = 1 << 2;
static const uint FlagFlexStretches = 1 << 3;
static const uint FlagFlexClamped   = 1 << 4;
static const uint FlagFlexGrows     = 1 << 5;
static const uint FlagIsContainer   = 1 << 6;
static const uint FlagFits          = 1 << 7;
static const uint FlagKeepsTop      = 1 << 8;
static const uint FlagKeepsLeft     = 1 << 9;
static const uint FlagHasScroll     = 1 << 10;
static const uint FlagHasAnchor     = 1 << 11;
static const uint FlagHasTransform  = 1 << 12;
static const uint FlagClips         = 1 << 13;
static const uint FlagHidden        = 1 << 14;
static const uint FlagTakesInput    = 1 << 15;
static const uint FlagSettled       = 1 << 22;
static const uint FlagSimpleWorld   = 1 << 23;

// Total groupshared = 32,516 bytes (< 32,768 guaranteed Vulkan minimum):
groupshared float2 sAsked[FastRows];                       // 4,096 B (asked -> world.place.origin after settle)
groupshared float4 sBox[FastRows];                         // 8,192 B (boxes -> laidBoxes)
groupshared float2 sPos[FastRows];                         // 4,096 B
groupshared uint sFlags[FastRows];                         // 2,048 B ([0..15] flags, [16..21] localIdx+1, 22 settled, 23 simpleWorld, [24..31] tree)
groupshared float sGrow[FastRows];                         // 2,048 B
groupshared uint sChildOrder[FastRows / 2];                // 1,024 B (2 × uint16 per uint)
groupshared uint sLevelStarts[FastLevels];                 //   128 B
groupshared uint2 sLevelParents[FastParents];              // 2,048 B
groupshared float4 sParentContainer[FastParents];          // 4,096 B
groupshared float2 sTreePtr[MostTrees];                    //   512 B
groupshared float4 sLevelWorld[2 * FastLevelWidth * 3];    // 4,224 B (ping-pong parent worlds per level, 3 × float4)
groupshared uint sHasComplexWorld;                         //     4 B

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
    sLevelWorld[b + 0] = w.place.basis;
    sLevelWorld[b + 1] = float4(w.place.origin, w.fade, asfloat(w.inner.state));
    sLevelWorld[b + 2] = w.inner.rect;
}

World loadSLevelWorld(uint layer, uint localIdx)
{
    uint b = (layer * FastLevelWidth + localIdx) * 3;
    float4 w0 = sLevelWorld[b + 0];
    float4 w1 = sLevelWorld[b + 1];
    float4 w2 = sLevelWorld[b + 2];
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

/// Settles layout box/position, computes world transform (compose + place), stores parent world if needed,
/// and stashes world origin + simple-world bit in shared memory for the parallel PointerIn/hits pass.
void settleAndPlaceFast(World above, uint row, uint f, uint nextLayer, Rectangle box, float2 at)
{
    sBox[row] = float4(box.min, box.max);
    laidBoxes[row] = box;
    laidPositions[row] = at;

    World world;
    if ((f & FlagHasTransform) == 0)
    {
        world.place = Affine(above.place.basis, above.place.apply(at));
        world.fade = above.fade;
    }
    else
    {
        TweenPose tween = tweenPoses[row];
        Affine localPlace = slid(at).then(groupPoses[row].affine()).then(turned(turns[row])).then(tween.around(box.centre()));
        world.place = above.place.then(localPlace);
        world.fade = above.fade * (opacities[row] * tween.fade());
    }
    world.cut = above.inner;
    world.inner = (f & FlagClips) != 0 ? world.cut.meet(world.place.bounds(box)) : world.cut;
    worlds[row] = world;

    uint localIdx = (f >> 16) & 0x3F;
    if (localIdx != 0)
        storeSLevelWorld(nextLayer, localIdx - 1, world);

    if (all(world.place.basis == float4(1, 0, 0, 1)) && world.cut.state == Uncut)
    {
        sAsked[row] = world.place.origin;
        sFlags[row] = f | FlagSettled | FlagSimpleWorld;
    }
    else
    {
        sFlags[row] = f | FlagSettled;
        sHasComplexWorld = 1;
    }
}

void ownLayoutFast(Rectangle parentBox, uint child, uint f, out Rectangle own, out float2 at)
{
    Rectangle given = boxFrom4(sBox[child]);
    own = (f & FlagFits) != 0 ? centred(sAsked[child]) : given;
    if ((f & FlagHasAnchor) != 0)
    {
        Anchor anchor = anchors[child];
        if (anchor.exists())
        {
            at = anchored(anchor, own, parentBox);
            return;
        }
    }
    at = sPos[child];
    if ((f & FlagKeepsTop) != 0)
        at.y += given.min.y - own.min.y;
    if ((f & FlagKeepsLeft) != 0)
        at.x += given.min.x - own.min.x;
}

[Pass(512, groups: 1)]
void layOutFast(uint thread)
{
    // Clear per-frame counters/hits without separate dispatches.
    if (thread < MostTrees)
        hits[thread] = uint4(0, NoSlot, 0, hitFrame);
    if (thread == 0)
    {
        chunkCount[0] = 0;
        sHasComplexWorld = 0;
    }

    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    uint warp = thread / waveSize;
    uint warps = FastWalkers / waveSize;

    // Parallel load of all rows (<= 512), level headers, parents (<= 256) and tree pointers in one step.
    if (thread < rowCount)
    {
        uint r = thread;
        Container c = containers[r];
        Flex flex = flexes[r];
        Rectangle box = boxes[r];
        float2 size = flex.exists() ? flex.natural : box.size();
        bool fits = fitsContent(c);
        if (fits)
            size = fitted(c, size, float2(0, 0));
        if (flex.exists())
            size = flex.clamp(size);

        sAsked[r] = size;
        sBox[r] = float4(box.min, box.max);
        sPos[r] = positions[r];
        sGrow[r] = flex.exists() ? flex.grow : 0.0;

        uint f = min(owners[r], MostTrees) << 24;
        if (ignoresLayout[r] != 0) f |= FlagIgnores;
        if (any(dropdownLists[r] != 0)) f |= FlagHasDropdown;
        if (flex.exists())
        {
            f |= FlagHasFlex;
            if (flex.stretches()) f |= FlagFlexStretches;
            if (any(flex.min != 0) || any(flex.max > 0)) f |= FlagFlexClamped;
            if (flex.grow > 0) f |= FlagFlexGrows;
        }
        if (c.exists()) f |= FlagIsContainer;
        if (fits) f |= FlagFits;
        if (c.keepsTop()) f |= FlagKeepsTop;
        if (c.keepsLeft()) f |= FlagKeepsLeft;
        if (scrolls[r].exists != 0) f |= FlagHasScroll;
        if (anchors[r].flags != 0) f |= FlagHasAnchor;
        GroupPose gp = groupPoses[r];
        TweenPose tp = tweenPoses[r];
        if (turns[r] != 0.0 || any(gp.basis != float4(1, 0, 0, 1)) || any(gp.origin.xy != 0.0)
            || any(tp.offsetScale != float4(0, 0, 1, 1)) || any(tp.turnFade.xy != float2(0, 1))
            || opacities[r] != 1.0)
            f |= FlagHasTransform;
        if (clips[r] != 0) f |= FlagClips;
        if (hidden[r] != 0) f |= FlagHidden;
        if (takesInput[r] != 0) f |= FlagTakesInput;
        sFlags[r] = f;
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
        sTreePtr[thread] = trees[thread].origin.zw;

    uint tagRow = 0, tagLocal = 0;
    if (thread < parentCount)
    {
        uint4 e = levelParents[thread];
        uint childCount = e.w & 0xFF;
        tagRow = e.x;
        tagLocal = (e.w >> 20) & 0x3F;
        sLevelParents[thread] = uint2(e.x | (e.y << 16), e.z | (childCount << 16));
        Container c = containers[e.x];
        uint cbits = (c.flags & 0xFF) | ((c.main & 3) << 8) | ((c.cross & 3) << 10);
        sParentContainer[thread] = float4(c.padding, c.spacing, c.skew, asfloat(cbits));
    }

    GroupMemoryBarrierWithGroupSync();

    // Tag each parent row with its within-level index + 1 in sFlags[16..21] without re-reading shared memory.
    if (tagLocal != 0)
        sFlags[tagRow] |= tagLocal << 16;

    GroupMemoryBarrierWithGroupSync();

    // Bottom-up fit: deepest level first, one warp per parent, skipping levels with no auto-sizing containers.
    for (uint level = rowLevels; level-- > 0;)
    {
        if ((fitLevelsMask & (1u << level)) == 0)
            continue;
        uint startAt = sLevelStarts[level];
        uint endAt = sLevelStarts[level + 1];
        for (uint at = startAt + warp; at < endAt; at += warps)
        {
            uint2 p = sLevelParents[at];
            uint row = p.x & 0xFFFF;
            uint rf = sFlags[row];
            if ((rf & FlagFits) == 0)
                continue;

            Container container = unpackSContainer(sParentContainer[at]);
            uint first = p.x >> 16;
            uint orderStart = p.y & 0xFFFF;
            uint childCount = (p.y >> 16) & 0xFF;

            bool active = lane < childCount;
            uint child = active ? (first + readSChildOrder(orderStart + lane)) : 0;
            uint cf = active ? sFlags[child] : 0;
            bool takes = active && (cf & FlagIgnores) == 0;
            float2 room = float2(0, 0);
            if (takes)
            {
                room = sAsked[child];
                if ((cf & FlagHasDropdown) != 0)
                    room = roomFor(dropdownLists[child], room, container);
            }

            float along = 0.0, across = 0.0;
            if (childCount == 1)
            {
                if (lane != 0)
                    continue;
                if (takes)
                {
                    along = container.along(room);
                    across = container.across(room);
                }
            }
            else if (childCount == 2)
            {
                float al = takes ? container.along(room) : 0.0;
                float ac = takes ? container.across(room) : 0.0;
                uint tk = takes ? 1u : 0u;
                float al1 = WaveReadLaneAt(al, 1);
                float ac1 = WaveReadLaneAt(ac, 1);
                uint tk1 = WaveReadLaneAt(tk, 1);
                if (lane != 0)
                    continue;
                along = al + al1 + ((tk + tk1 > 1) ? container.spacing : 0.0);
                across = max(ac, ac1);
            }
            else
            {
                bool fitAlong = container.isHorizontal() ? container.fitsWidth() : container.fitsHeight();
                bool fitAcross = container.isHorizontal() ? container.fitsHeight() : container.fitsWidth();
                if (fitAlong)
                {
                    along = WaveActiveSum(takes ? container.along(room) : 0.0);
                    uint count = WaveActiveCountBits(takes);
                    if (count > 1)
                        along += container.spacing * (count - 1);
                }
                if (fitAcross)
                    across = WaveActiveMax(takes ? container.across(room) : 0.0);
                if (lane != 0)
                    continue;
            }

            float2 size = fitted(container, sAsked[row], container.size(along, across));
            if ((rf & FlagFlexClamped) != 0)
                size = flexes[row].clamp(size);
            else if ((rf & FlagHasFlex) != 0)
                size = max(size, float2(0, 0));
            sAsked[row] = size;
        }
        GroupMemoryBarrierWithGroupSync();
    }

    // Top rows (no parent): settle layout and compute world (into layer 0).
    uint topAt = sLevelStarts[rowLevels] + thread;
    if (topAt < sLevelStarts[rowLevels + 1])
    {
        World identityWorld = World();
        uint row = sLevelParents[topAt].x & 0xFFFF;
        uint f = sFlags[row];
        Rectangle given = boxFrom4(sBox[row]);
        Rectangle box = (f & FlagFits) != 0 ? centred(sAsked[row]) : given;
        float2 pos = sPos[row];
        if ((f & FlagKeepsTop) != 0)
            pos.y += given.min.y - box.min.y;
        if ((f & FlagKeepsLeft) != 0)
            pos.x += given.min.x - box.min.x;
        settleAndPlaceFast(identityWorld, row, f, 0, box, pos);
    }
    GroupMemoryBarrierWithGroupSync();

    // Single top-down pass: arrange + compose + place, one warp per parent.
    for (uint level = 0; level < rowLevels; level++)
    {
        uint startAt = sLevelStarts[level];
        uint endAt = sLevelStarts[level + 1];
        uint curLayer = level & 1;
        uint nextLayer = curLayer ^ 1;
        for (uint at = startAt + warp; at < endAt; at += warps)
        {
            uint2 p = sLevelParents[at];
            uint row = p.x & 0xFFFF;
            uint first = p.x >> 16;
            uint orderStart = p.y & 0xFFFF;
            uint childCount = (p.y >> 16) & 0xFF;

            Rectangle parentBox = boxFrom4(sBox[row]);
            World above = loadSLevelWorld(curLayer, at - startAt);
            uint pf = sFlags[row];

            bool active = lane < childCount;
            uint cRow = active ? (first + readSChildOrder(orderStart + lane)) : 0;
            uint cf = active ? sFlags[cRow] : 0;
            Rectangle own = Rectangle();
            float2 atPos = float2(0, 0);

            if ((pf & FlagIsContainer) == 0)
            {
                if (active)
                    ownLayoutFast(parentBox, cRow, cf, own, atPos);
            }
            else
            {
                Container stack = unpackSContainer(sParentContainer[at]);
                float2 inside = parentBox.size() - stack.padding * 2;
                bool takes = active && (cf & FlagIgnores) == 0;

                float2 cSize = float2(0, 0);
                float2 cList = float2(0, 0);
                float cGrow = 0.0;
                float cMost = 0.0;

                if (takes)
                {
                    cSize = sAsked[cRow];
                    if (stack.cross == AlignStretch || (cf & FlagFlexStretches) != 0)
                        cSize = stack.size(stack.along(cSize), stack.across(inside));
                    if ((cf & FlagFlexGrows) != 0)
                        cGrow = sGrow[cRow];
                    if ((cf & FlagFlexClamped) != 0)
                    {
                        Flex flex = flexes[cRow];
                        cSize = flex.clamp(cSize);
                        cMost = stack.along(flex.max);
                        if (cGrow > 0 && cMost > 0 && stack.along(cSize) >= cMost)
                            cGrow = 0;
                    }
                    else if ((cf & FlagHasFlex) != 0)
                    {
                        cSize = max(cSize, float2(0, 0));
                    }
                    if ((cf & FlagHasDropdown) != 0)
                        cList = dropdownLists[cRow];
                }

                float baseAlong = stack.along(cSize);
                float baseRoom = takes ? stack.along(roomFor(cList, cSize, stack)) : 0.0;
                float along = baseAlong;
                float before = 0.0;

                if (childCount == 1)
                {
                    if (lane == 0 && takes)
                    {
                        float spare = stack.along(inside) - baseRoom;
                        if (cGrow > 0 && spare > 0.001)
                        {
                            along += spare;
                            if (cMost > 0)
                                along = min(along, cMost);
                        }
                        float total = stack.along(roomFor(cList, stack.size(along, stack.across(cSize)), stack));
                        before = start(stack, parentBox, total);
                    }
                }
                else if (!WaveActiveAnyTrue(cGrow > 0))
                {
                    float step = takes ? (baseRoom + stack.spacing) : 0.0;
                    if (childCount == 2 && stack.main == AlignStart)
                    {
                        float step0 = WaveReadLaneAt(step, 0);
                        before = -stack.along(parentBox.size()) * 0.5 + stack.padding + (lane == 1 ? step0 : 0.0);
                    }
                    else
                    {
                        float prefix = WavePrefixSum(step);
                        if (stack.main == AlignStart)
                        {
                            before = -stack.along(parentBox.size()) * 0.5 + stack.padding + prefix;
                        }
                        else
                        {
                            uint count = WaveActiveCountBits(takes);
                            float total = count > 0 ? (WaveReadLaneAt(prefix + step, waveSize - 1) - stack.spacing) : 0.0;
                            before = start(stack, parentBox, total) + prefix;
                        }
                    }
                }
                else
                {
                    uint count = WaveActiveCountBits(takes);
                    float used = WaveActiveSum(baseRoom);
                    float weights = WaveActiveSum(cGrow);
                    bool capped = WaveActiveAnyTrue(cGrow > 0 && cMost > 0);
                    bool listed = WaveActiveAnyTrue(any(cList != 0));

                    float gaps = count > 1 ? stack.spacing * (count - 1) : 0;
                    used += gaps;

                    float spare = stack.along(inside) - used, free = spare, each = 0;
                    if (weights > 0 && spare > 0.001)
                    {
                        float left = weights;
                        each = free / left;
                        for (uint round = 0; capped && round < 64; round++)
                        {
                            bool hit = cGrow > 0 && cMost > 0 && baseAlong + each * cGrow >= cMost;
                            float taken = WaveActiveSum(hit ? (cMost - baseAlong) : 0.0);
                            float stopped = WaveActiveSum(hit ? cGrow : 0.0);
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

                    if (takes && cGrow > 0 && each > 0)
                    {
                        along += each * cGrow;
                        if (cMost > 0)
                            along = min(along, cMost);
                    }
                    float room = takes ? stack.along(roomFor(cList, stack.size(along, stack.across(cSize)), stack)) : 0.0;
                    float total = used;
                    if (each > 0)
                    {
                        total += spare;
                        if (listed)
                            total = gaps + WaveActiveSum(room);
                    }

                    float step = takes ? (room + stack.spacing) : 0.0;
                    before = start(stack, parentBox, total) + WavePrefixSum(step);
                }

                if (active)
                {
                    if (!takes)
                    {
                        ownLayoutFast(parentBox, cRow, cf, own, atPos);
                    }
                    else
                    {
                        float2 size = stack.size(along, stack.across(cSize));
                        atPos = stack.size(before + along * 0.5, crossOffset(stack, parentBox, stack.across(size)));
                        if (stack.skew != 0 && !stack.isHorizontal())
                            atPos.x -= tan(stack.skew) * atPos.y;
                        own = centred(size);
                    }
                }
            }

            if (active)
            {
                if (lane == 0 && (pf & FlagHasScroll) != 0)
                {
                    Scroll scroll = scrolls[row];
                    if (scroll.exists != 0)
                    {
                        float room = parentBox.size().y, height = own.size().y;
                        atPos.y = -room * 0.5 + height * 0.5 - clamp(scroll.offset, 0, max(0, height - room));
                    }
                }
                settleAndPlaceFast(above, cRow, cf, nextLayer, own, atPos);
            }
        }
        GroupMemoryBarrierWithGroupSync();
    }

    // Parallel coalesced PointerIn + hit-testing across all settled rows (zero global World reads for uncut translations).
    if (sHasComplexWorld != 0)
        AllMemoryBarrierWithGroupSync();

    if (thread < rowCount)
    {
        uint r = thread;
        uint f = sFlags[r];
        if ((f & FlagSettled) != 0)
        {
            Rectangle box = boxFrom4(sBox[r]);
            uint tree = f >> 24;
            float2 p = tree < MostTrees ? sTreePtr[tree] : trees[owners[r]].origin.zw;
            float2 size = max(box.size(), float2(1e-6, 1e-6));
            float2 localP, perX, perY;
            Cut cut = Cut();

            if ((f & FlagSimpleWorld) != 0)
            {
                localP = p - sAsked[r];
                perX = float2(1.0 / size.x, 0.0);
                perY = float2(0.0, 1.0 / size.y);
            }
            else
            {
                World world = worlds[r];
                cut = world.cut;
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
            }

            PointerIn pointing;
            pointing.atAndPerX = float4((localP - box.min) / size, perX);
            pointing.perYAndCut = float4(perY, float(cut.state), (f & FlagHidden) != 0 ? 1 : 0);
            pointing.left = cut.rect;
            pointerIns[r] = pointing;

            if ((f & (FlagHidden | FlagTakesInput)) == FlagTakesInput && tree < MostTrees && cut.keeps(p) && box.holds(localP))
            {
                uint slot = r - trees[tree].bases.x;
                uint bid = ((min(ranks[r], 0xFFFEu) + 1) << 16) | (slot & 0xFFFFu);
                InterlockedMax(hits[tree].x, bid);
            }
        }
    }
}

// ===================================================================================================================
// General fallback: trees > 512 rows, > 256 parents, > 32 children per parent, > 44 parents/level, or grids
// ===================================================================================================================

static const uint LargeWalkers = 256;

float2 keptEdgesGlobal(uint row, Container container, float2 at, Rectangle box)
{
    if (!container.keepsTop() && !container.keepsLeft())
        return at;
    Rectangle given = boxes[row];
    if (container.keepsTop())
        at.y += given.min.y - box.min.y;
    if (container.keepsLeft())
        at.x += given.min.x - box.min.x;
    return at;
}

void settleGlobal(uint row, Rectangle box, float2 at)
{
    laidBoxes[row] = box;
    laidPositions[row] = at;
}

void placeGlobal(Rectangle parentBox, Scroll scroll, uint k, uint child, Rectangle own, float2 at)
{
    if (k == 0 && scroll.exists != 0)
    {
        float room = parentBox.size().y, height = own.size().y;
        at.y = -room * 0.5 + height * 0.5 - clamp(scroll.offset, 0, max(0, height - room));
    }
    settleGlobal(child, own, at);
}

void placeOwnGlobal(Rectangle parentBox, Scroll scroll, uint k, uint child)
{
    Container container = containers[child];
    Rectangle own = fitsContent(container) ? centred(asked[child]) : boxes[child];
    Anchor anchor = anchors[child];
    float2 at = anchor.exists() ? anchored(anchor, own, parentBox) : keptEdgesGlobal(child, container, positions[child], own);
    placeGlobal(parentBox, scroll, k, child, own, at);
}

uint columnsOf(Container grid) { return max(grid.columns, 1); }

float columnWidthGlobal(uint first, uint orderStart, uint count, uint columns, uint column)
{
    float width = 0;
    uint index = 0;
    for (uint k = 0; k < count; k++)
    {
        uint child = first + childOrder[orderStart + k];
        if (ignoresLayout[child] == 0 && index++ % columns == column)
            width = max(width, asked[child].x);
    }
    return width;
}

float lineHeightGlobal(uint first, uint orderStart, uint count, uint from, uint columns)
{
    float height = 0;
    uint taken = 0;
    for (uint k = from; k < count && taken < columns; k++)
    {
        uint child = first + childOrder[orderStart + k];
        if (ignoresLayout[child] != 0)
            continue;
        height = max(height, asked[child].y);
        taken++;
    }
    return height;
}

float2 gridSizeGlobal(Container grid, uint first, uint orderStart, uint childCount)
{
    uint columns = columnsOf(grid), count = 0;
    float height = 0, line = 0;
    for (uint k = 0; k < childCount; k++)
    {
        uint child = first + childOrder[orderStart + k];
        if (ignoresLayout[child] != 0)
            continue;
        line = max(line, asked[child].y);
        if (++count % columns == 0)
        {
            height += line;
            line = 0;
        }
    }

    uint rows = (count + columns - 1) / columns, used = min(columns, count);
    float width = 0;
    for (uint c = 0; c < used; c++)
        width += columnWidthGlobal(first, orderStart, childCount, columns, c);
    if (count % columns != 0)
        height += line;
    if (used > 1)
        width += grid.spacing * (used - 1);
    if (rows > 1)
        height += grid.rowSpacing * (rows - 1);
    return float2(width, height);
}

void arrangeGridGlobal(Container grid, Rectangle parentBox, Scroll scroll, uint first, uint orderStart, uint childCount)
{
    float2 extent = gridSizeGlobal(grid, first, orderStart, childCount), size = parentBox.size();
    float left = grid.main == AlignStart ? -size.x * 0.5 + grid.padding
        : grid.main == AlignEnd ? size.x * 0.5 - grid.padding - extent.x : -extent.x * 0.5;
    float top = grid.cross == AlignStart ? -size.y * 0.5 + grid.padding
        : grid.cross == AlignEnd ? size.y * 0.5 - grid.padding - extent.y : -extent.y * 0.5;

    uint columns = columnsOf(grid), index = 0;
    float y = top, height = 0, x = left;
    for (uint k = 0; k < childCount; k++)
    {
        uint child = first + childOrder[orderStart + k];
        if (ignoresLayout[child] != 0)
        {
            placeOwnGlobal(parentBox, scroll, k, child);
            continue;
        }

        uint column = index++ % columns;
        if (column == 0)
        {
            y += height + (index > 1 ? grid.rowSpacing : 0);
            height = lineHeightGlobal(first, orderStart, childCount, k, columns);
            x = left;
        }

        float width = columnWidthGlobal(first, orderStart, childCount, columns, column);
        placeGlobal(parentBox, scroll, k, child, centred(asked[child]), float2(x + width * 0.5, y + height * 0.5));
        x += width + grid.spacing;
    }
}

struct Kid
{
    uint row;
    uint takes;
    float2 size;
    float2 list;
    float grow;
    float most;

    float grown(Container stack, float each)
    {
        float along = stack.along(size);
        if (grow <= 0 || each <= 0)
            return along;
        along += each * grow;
        return most > 0 ? min(along, most) : along;
    }

    float room(Container stack, float along) { return stack.along(roomFor(list, stack.size(along, stack.across(size)), stack)); }
};

Kid emptyKid()
{
    Kid kid;
    kid.row = 0; kid.takes = 0;
    kid.size = float2(0, 0); kid.list = float2(0, 0);
    kid.grow = 0; kid.most = 0;
    return kid;
}

Kid readKidGlobal(Container stack, float2 inside, uint row)
{
    Kid kid = emptyKid();
    kid.row = row;
    kid.takes = ignoresLayout[row] == 0 ? 1 : 0;
    if (kid.takes == 0)
        return kid;

    Flex flex = flexes[row];
    float2 size = asked[row];
    if (stack.cross == AlignStretch || (flex.exists() && flex.stretches()))
        size = stack.size(stack.along(size), stack.across(inside));
    if (flex.exists())
    {
        size = flex.clamp(size);
        kid.most = stack.along(flex.max);
        if (flex.grow > 0 && !(kid.most > 0 && stack.along(size) >= kid.most))
            kid.grow = flex.grow;
    }

    kid.size = size;
    kid.list = dropdownLists[row];
    return kid;
}

[Pass(256, groups: 1)]
void layOutLarge(uint thread)
{
    if (thread < MostTrees)
        hits[thread] = uint4(0, NoSlot, 0, hitFrame);
    if (thread == 0)
        chunkCount[0] = 0;

    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    uint warp = thread / waveSize;
    uint warps = LargeWalkers / waveSize;

    for (uint r = thread; r < rowCount; r += LargeWalkers)
    {
        Container container = containers[r];
        Flex flex = flexes[r];
        float2 size = flex.exists() ? flex.natural : boxes[r].size();
        if (fitsContent(container))
            size = fitted(container, size, float2(0, 0));
        if (flex.exists())
            size = flex.clamp(size);
        asked[r] = size;
    }
    AllMemoryBarrierWithGroupSync();

    for (uint level = rowLevels; level-- > 0;)
    {
        uint startAt = levelStarts[level];
        uint endAt = levelStarts[level + 1];
        for (uint at = startAt + warp; at < endAt; at += warps)
        {
            uint4 e = levelParents[at];
            uint row = e.x, first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
            Container container = containers[row];
            if (!fitsContent(container))
                continue;

            float2 content;
            if (container.isGrid())
            {
                if (lane != 0)
                    continue;
                content = gridSizeGlobal(container, first, orderStart, childCount);
            }
            else
            {
                uint count = 0;
                float along = 0, across = 0;
                for (uint base = 0; base < childCount; base += waveSize)
                {
                    uint k = base + lane;
                    bool active = k < childCount;
                    uint child = active ? (first + childOrder[orderStart + k]) : 0;
                    bool takes = active && ignoresLayout[child] == 0;
                    float2 room = takes ? roomFor(dropdownLists[child], asked[child], container) : float2(0, 0);
                    along += WaveActiveSum(takes ? container.along(room) : 0.0);
                    across = max(across, WaveActiveMax(takes ? container.across(room) : 0.0));
                    count += WaveActiveCountBits(takes);
                }
                if (lane != 0)
                    continue;
                if (count > 1)
                    along += container.spacing * (count - 1);
                content = container.size(along, across);
            }

            Flex flex = flexes[row];
            float2 size = flex.exists() ? flex.natural : boxes[row].size();
            size = fitted(container, size, content);
            if (flex.exists())
                size = flex.clamp(size);
            asked[row] = size;
        }
        AllMemoryBarrierWithGroupSync();
    }

    uint topStart = levelStarts[rowLevels];
    uint topEnd = levelStarts[rowLevels + 1];
    for (uint at = topStart + thread; at < topEnd; at += LargeWalkers)
    {
        uint row = levelParents[at].x;
        Container container = containers[row];
        Rectangle box = fitsContent(container) ? centred(asked[row]) : boxes[row];
        settleGlobal(row, box, keptEdgesGlobal(row, container, positions[row], box));
    }
    AllMemoryBarrierWithGroupSync();

    for (uint level = 0; level < rowLevels; level++)
    {
        uint startAt = levelStarts[level];
        uint endAt = levelStarts[level + 1];
        for (uint at = startAt + warp; at < endAt; at += warps)
        {
            uint4 e = levelParents[at];
            uint row = e.x, first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
            Rectangle parentBox = laidBoxes[row];
            Scroll scroll = scrolls[row];
            Container container = containers[row];
            if (!container.exists())
            {
                for (uint k = lane; k < childCount; k += waveSize)
                    placeOwnGlobal(parentBox, scroll, k, first + childOrder[orderStart + k]);
            }
            else if (container.isGrid())
            {
                if (lane == 0)
                    arrangeGridGlobal(container, parentBox, scroll, first, orderStart, childCount);
            }
            else
            {
                float2 inside = parentBox.size() - container.padding * 2;
                uint count = 0;
                float used = 0, weights = 0;
                bool capped = false, listed = false;
                for (uint base = 0; base < childCount; base += waveSize)
                {
                    uint k = base + lane;
                    bool active = k < childCount;
                    Kid kid = active ? readKidGlobal(container, inside, first + childOrder[orderStart + k]) : emptyKid();
                    bool takes = active && kid.takes != 0;
                    count += WaveActiveCountBits(takes);
                    used += WaveActiveSum(takes ? kid.room(container, container.along(kid.size)) : 0.0);
                    weights += WaveActiveSum(kid.grow);
                    capped = capped || WaveActiveAnyTrue(kid.grow > 0 && kid.most > 0);
                    listed = listed || WaveActiveAnyTrue(any(kid.list != 0));
                }

                float gaps = count > 1 ? container.spacing * (count - 1) : 0;
                used += gaps;

                float spare = container.along(inside) - used, free = spare, each = 0;
                if (weights > 0 && spare > 0.001)
                {
                    float left = weights;
                    each = free / left;
                    for (uint round = 0; capped && round < 64; round++)
                    {
                        float taken = 0, stopped = 0;
                        for (uint base = 0; base < childCount; base += waveSize)
                        {
                            uint k = base + lane;
                            bool active = k < childCount;
                            Kid kid = active ? readKidGlobal(container, inside, first + childOrder[orderStart + k]) : emptyKid();
                            bool hit = kid.grow > 0 && kid.most > 0 && container.along(kid.size) + each * kid.grow >= kid.most;
                            taken += WaveActiveSum(hit ? (kid.most - container.along(kid.size)) : 0.0);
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
                {
                    total += spare;
                    if (listed)
                    {
                        total = gaps;
                        for (uint base = 0; base < childCount; base += waveSize)
                        {
                            uint k = base + lane;
                            bool active = k < childCount;
                            Kid kid = active ? readKidGlobal(container, inside, first + childOrder[orderStart + k]) : emptyKid();
                            bool takes = active && kid.takes != 0;
                            total += WaveActiveSum(takes ? kid.room(container, kid.grown(container, each)) : 0.0);
                        }
                    }
                }

                float carry = start(container, parentBox, total);
                for (uint base = 0; base < childCount; base += waveSize)
                {
                    uint k = base + lane;
                    bool active = k < childCount;
                    Kid kid = active ? readKidGlobal(container, inside, first + childOrder[orderStart + k]) : emptyKid();
                    bool takes = active && kid.takes != 0;
                    float along = takes ? kid.grown(container, each) : 0.0;
                    float room = takes ? kid.room(container, along) : 0.0;
                    float step = takes ? (room + container.spacing) : 0.0;
                    float before = carry + WavePrefixSum(step);
                    carry += WaveActiveSum(step);
                    if (active)
                    {
                        if (!takes)
                            placeOwnGlobal(parentBox, scroll, k, kid.row);
                        else
                        {
                            float2 size = container.size(along, container.across(kid.size));
                            float2 atPos = container.size(before + along * 0.5, crossOffset(container, parentBox, container.across(size)));
                            if (container.skew != 0 && !container.isHorizontal())
                                atPos.x -= tan(container.skew) * atPos.y;
                            placeGlobal(parentBox, scroll, k, kid.row, centred(size), atPos);
                        }
                    }
                }
            }
        }
        AllMemoryBarrierWithGroupSync();
    }
}
