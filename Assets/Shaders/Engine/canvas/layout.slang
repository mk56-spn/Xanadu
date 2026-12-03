// Layout, world placement and hit-testing (Docs/render-graph.md "Layout on the GPU"): what both paths share, and the
// general path. graph.slang picks one each frame:
//
//   layOutFast   (layout_fast.slang) rowCount <= 512, parentCount <= 256, rowLevels < 31, maxLevelParents <= 44, no
//                grids: one workgroup lays out, places and hit-tests every tree in groupshared memory.
//   prepLarge, layOutLarge, hitLarge (below): anything bigger, or with grids.
//
// Writes `laidBoxes`, `laidPositions` (rows.slang), `worlds`, `hits` and `pointerIns`.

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

/// A row with children, as layout walks it: where its children are, and its container packed (packContainer).
struct LevelParent
{
    uint4 range;        // row, first row of its tree, orderStart, childCount | (index in its level + 1) << 20
    float4 container;   // padding, spacing, skew, flags | main << 8 | cross << 10 (as uint bits)
};

/// Every drawn tree's parents level by level, then top rows (Rendering/Kept/LevelParents.cs).
[Host] List<LevelParent> levelParents;
[Host] List<uint> levelStarts;
/// For every place in childOrder, the levelParents entry its child hangs under plus one, and that entry's level above
/// bit 16 (0: a place no parent uses).
[Host] List<uint> childEntries;

// ---- Shared math helpers ------------------------------------------------------------------------------------------

/// A container as a level parent carries it: padding, spacing, skew, and its flags and alignments as uint bits.
float4 packContainer(Container c)
{
    return float4(c.padding, c.spacing, c.skew, asfloat((c.flags & 0xFF) | ((c.main & 3) << 8) | ((c.cross & 3) << 10)));
}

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

// ---- What a row's own inputs say, packed (both paths) ------------------------------------------------------------

/// A row's flags: what its own inputs say, packed so a walk tests a bit instead of reading the list. The fast path
/// keeps its index in its level's parents plus one in [16..21]; [24..31] is its tree.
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

/// A row's layout inputs: its starting asked size, given box, and packed flags (Flag*).
struct RowIn
{
    float2 asked;
    float4 box;
    uint flags;
};

/// Reads every input of row `r` before working on any: each load is issued up front with no branch between them, so
/// they all wait together. Lists are reached by pointer, so the driver can't lift a load out of a branch (or past a
/// short-circuit) itself, and one behind a branch waits its own full trip to memory.
RowIn readRow(uint r)
{
    Container c = containers[r];
    Flex flex = flexes[r];
    Rectangle box = boxes[r];
    uint owner = owners[r];
    uint ignores = ignoresLayout[r];
    float2 list = dropdownLists[r];
    float scroll = scrolls[r].exists;
    uint anchor = anchors[r].flags;
    GroupPose gp = groupPoses[r];
    TweenPose tp = tweenPoses[r];
    float turn = turns[r];
    float opacity = opacities[r];
    uint clip = clips[r];
    uint hide = hidden[r];
    uint input = takesInput[r];

    bool flexed = flex.exists();
    bool fits = fitsContent(c);
    float2 size = flexed ? flex.natural : box.size();
    size = fits ? fitted(c, size, float2(0, 0)) : size;
    size = flexed ? flex.clamp(size) : size;

    uint f = min(owner, MostTrees) << 24;
    f |= select(ignores != 0, FlagIgnores, 0u);
    f |= select(any(list != 0), FlagHasDropdown, 0u);
    if (flexed)
    {
        f |= FlagHasFlex;
        f |= select(flex.stretches(), FlagFlexStretches, 0u);
        f |= select(any(flex.min != 0) | any(flex.max > 0), FlagFlexClamped, 0u);
        f |= select(flex.grow > 0, FlagFlexGrows, 0u);
    }
    f |= select(c.exists(), FlagIsContainer, 0u);
    f |= select(fits, FlagFits, 0u);
    f |= select(c.keepsTop(), FlagKeepsTop, 0u);
    f |= select(c.keepsLeft(), FlagKeepsLeft, 0u);
    f |= select(scroll != 0, FlagHasScroll, 0u);
    f |= select(anchor != 0, FlagHasAnchor, 0u);
    bool moved = (turn != 0.0) | any(gp.basis != float4(1, 0, 0, 1)) | any(gp.origin.xy != 0.0)
        | any(tp.offsetScale != float4(0, 0, 1, 1)) | any(tp.turnFade.xy != float2(0, 1)) | (opacity != 1.0);
    f |= select(moved, FlagHasTransform, 0u);
    f |= select(clip != 0, FlagClips, 0u);
    f |= select(hide != 0, FlagHidden, 0u);
    f |= select(input != 0, FlagTakesInput, 0u);

    RowIn row;
    row.asked = size;
    row.box = float4(box.min, box.max);
    row.flags = f;
    return row;
}

// ===================================================================================================================
// General fused path: trees > 512 rows, > 256 parents, > 44 parents/level, or grids.
//   prepLarge   [Pass(over: rowCount)] across all SMs: computes asked[r] and packed rowFlags[r].
//   layOutLarge [Pass(512, groups: 1)] 16 warps: flag-gated bottom-up fit + fused top-down arrange/compose/place
//               (skips turns/opacities/poses/tweens/clips/flexes/anchors/scrolls/dropdowns unless flagged).
//   hitLarge    [Pass(over: rowCount)] across all SMs: coalesced PointerIn + hit-testing.
// ===================================================================================================================

static const uint LargeWalkers = 512;

/// Multi-SM prep: computes initial asked[r] and packs all per-row boolean/presence flags into rowFlags[r]
/// so layOutLarge skips reading unused global buffers (turns, poses, tweens, opacities, clips, flexes, anchors, etc.).
[Pass(over: rowCount)]
void prepLarge(uint r)
{
    RowIn row = readRow(r);
    asked[r] = row.asked;
    rowFlags[r] = row.flags;
}

float2 keptEdgesLarge(uint row, uint f, float2 at, Rectangle box)
{
    if ((f & (FlagKeepsTop | FlagKeepsLeft)) == 0)
        return at;
    Rectangle given = boxes[row];
    if ((f & FlagKeepsTop) != 0)
        at.y += given.min.y - box.min.y;
    if ((f & FlagKeepsLeft) != 0)
        at.x += given.min.x - box.min.x;
    return at;
}

/// Settles layout box/position and immediately computes and writes World transform (flag-gated: skips 5 global
/// buffers on 99% of rows that have no transform or clip).
void settleAndPlaceLarge(World above, uint row, uint f, Rectangle box, float2 at)
{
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
        TweenPose tp = tweenPoses[row];
        Affine localPlace = slid(at).then(groupPoses[row].affine()).then(turned(turns[row])).then(tp.around(box.centre()));
        world.place = above.place.then(localPlace);
        world.fade = above.fade * (opacities[row] * tp.fade());
    }
    world.cut = above.inner;
    world.inner = (f & FlagClips) != 0 ? world.cut.meet(world.place.bounds(box)) : world.cut;
    worlds[row] = LaidWorld(world);
}

void placeLarge(World above, Rectangle parentBox, Scroll scroll, bool hasScroll, uint k, uint child, uint cf, Rectangle own, float2 at)
{
    if (k == 0 && hasScroll)
    {
        float room = parentBox.size().y, height = own.size().y;
        at.y = -room * 0.5 + height * 0.5 - clamp(scroll.offset, 0, max(0, height - room));
    }
    settleAndPlaceLarge(above, child, cf, own, at);
}

void placeOwnLarge(World above, Rectangle parentBox, Scroll scroll, bool hasScroll, uint k, uint child, uint cf)
{
    Rectangle own = (cf & FlagFits) != 0 ? centred(asked[child]) : boxes[child];
    float2 at;
    if ((cf & FlagHasAnchor) != 0)
        at = anchored(anchors[child], own, parentBox);
    else
        at = keptEdgesLarge(child, cf, positions[child], own);
    placeLarge(above, parentBox, scroll, hasScroll, k, child, cf, own, at);
}

uint columnsOf(Container grid) { return max(grid.columns, 1); }

static const uint MaxFastGridCols = 32;

float columnWidthGlobal(uint first, uint orderStart, uint count, uint columns, uint column)
{
    float width = 0;
    uint index = 0;
    for (uint k = 0; k < count; k++)
    {
        uint child = first + childOrder[orderStart + k];
        if ((rowFlags[child] & FlagIgnores) == 0 && index++ % columns == column)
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
        if ((rowFlags[child] & FlagIgnores) != 0)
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
    if (columns <= MaxFastGridCols)
    {
        float colW[MaxFastGridCols];
        for (uint c = 0; c < columns; c++)
            colW[c] = 0;
        for (uint k = 0; k < childCount; k++)
        {
            uint child = first + childOrder[orderStart + k];
            if ((rowFlags[child] & FlagIgnores) != 0)
                continue;
            float2 sz = asked[child];
            uint col = count % columns;
            colW[col] = max(colW[col], sz.x);
            line = max(line, sz.y);
            if (++count % columns == 0)
            {
                height += line;
                line = 0;
            }
        }
        uint rows = (count + columns - 1) / columns, used = min(columns, count);
        float width = 0;
        for (uint c = 0; c < used; c++)
            width += colW[c];
        if (count % columns != 0)
            height += line;
        if (used > 1)
            width += grid.spacing * (used - 1);
        if (rows > 1)
            height += grid.rowSpacing * (rows - 1);
        return float2(width, height);
    }

    for (uint k = 0; k < childCount; k++)
    {
        uint child = first + childOrder[orderStart + k];
        if ((rowFlags[child] & FlagIgnores) != 0)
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

void arrangeGridLarge(World above, Container grid, Rectangle parentBox, Scroll scroll, bool hasScroll, uint first, uint orderStart, uint childCount)
{
    uint columns = columnsOf(grid);
    float colW[MaxFastGridCols];
    bool fastCols = columns <= MaxFastGridCols;
    float2 extent;
    if (fastCols)
    {
        for (uint c = 0; c < columns; c++)
            colW[c] = 0;
        uint count = 0;
        float height = 0, line = 0;
        for (uint k = 0; k < childCount; k++)
        {
            uint child = first + childOrder[orderStart + k];
            if ((rowFlags[child] & FlagIgnores) != 0)
                continue;
            float2 sz = asked[child];
            uint col = count % columns;
            colW[col] = max(colW[col], sz.x);
            line = max(line, sz.y);
            if (++count % columns == 0)
            {
                height += line;
                line = 0;
            }
        }
        uint rows = (count + columns - 1) / columns, used = min(columns, count);
        float width = 0;
        for (uint c = 0; c < used; c++)
            width += colW[c];
        if (count % columns != 0)
            height += line;
        if (used > 1)
            width += grid.spacing * (used - 1);
        if (rows > 1)
            height += grid.rowSpacing * (rows - 1);
        extent = float2(width, height);
    }
    else
    {
        extent = gridSizeGlobal(grid, first, orderStart, childCount);
    }

    float2 size = parentBox.size();
    float left = grid.main == AlignStart ? -size.x * 0.5 + grid.padding
        : grid.main == AlignEnd ? size.x * 0.5 - grid.padding - extent.x : -extent.x * 0.5;
    float top = grid.cross == AlignStart ? -size.y * 0.5 + grid.padding
        : grid.cross == AlignEnd ? size.y * 0.5 - grid.padding - extent.y : -extent.y * 0.5;

    uint index = 0;
    float y = top, height = 0, x = left;
    for (uint k = 0; k < childCount; k++)
    {
        uint child = first + childOrder[orderStart + k];
        uint cf = rowFlags[child];
        if ((cf & FlagIgnores) != 0)
        {
            placeOwnLarge(above, parentBox, scroll, hasScroll, k, child, cf);
            continue;
        }

        uint column = index++ % columns;
        if (column == 0)
        {
            y += height + (index > 1 ? grid.rowSpacing : 0);
            height = lineHeightGlobal(first, orderStart, childCount, k, columns);
            x = left;
        }

        float width = fastCols ? colW[column] : columnWidthGlobal(first, orderStart, childCount, columns, column);
        placeLarge(above, parentBox, scroll, hasScroll, k, child, cf, centred(asked[child]), float2(x + width * 0.5, y + height * 0.5));
        x += width + grid.spacing;
    }
}

struct Kid
{
    uint row;
    uint flags;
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
    kid.row = 0; kid.flags = 0; kid.takes = 0;
    kid.size = float2(0, 0); kid.list = float2(0, 0);
    kid.grow = 0; kid.most = 0;
    return kid;
}

Kid readKidLarge(Container stack, float2 inside, uint row)
{
    Kid kid = emptyKid();
    kid.row = row;
    uint cf = rowFlags[row];
    kid.flags = cf;
    if ((cf & FlagIgnores) != 0)
        return kid;
    kid.takes = 1;

    float2 size = asked[row];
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

[Pass(512, groups: 1)]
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

    // Bottom-up fit: deepest level first, skipping levels with no auto-sizing containers.
    for (uint level = rowLevels; level-- > 0;)
    {
        if (level < 31 && (fitLevelsMask & (1u << level)) == 0)
            continue;
        uint startAt = levelStarts[level];
        uint endAt = levelStarts[level + 1];
        for (uint at = startAt + warp; at < endAt; at += warps)
        {
            uint4 e = levelParents[at].range;
            uint row = e.x;
            uint rf = rowFlags[row];
            if ((rf & FlagFits) == 0)
                continue;

            uint first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
            Container container = containers[row];

            float2 content;
            if (container.isGrid())
            {
                if (lane != 0)
                    continue;
                content = gridSizeGlobal(container, first, orderStart, childCount);
            }
            else if (childCount == 1)
            {
                if (lane != 0)
                    continue;
                uint child = first + childOrder[orderStart];
                uint cf = rowFlags[child];
                float2 room = float2(0, 0);
                if ((cf & FlagIgnores) == 0)
                {
                    room = asked[child];
                    if ((cf & FlagHasDropdown) != 0)
                        room = roomFor(dropdownLists[child], room, container);
                }
                content = room;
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
                    uint cf = active ? rowFlags[child] : 0;
                    bool takes = active && (cf & FlagIgnores) == 0;
                    float2 room = float2(0, 0);
                    if (takes)
                    {
                        room = asked[child];
                        if ((cf & FlagHasDropdown) != 0)
                            room = roomFor(dropdownLists[child], room, container);
                    }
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

            float2 size = fitted(container, asked[row], content);
            if ((rf & FlagFlexClamped) != 0)
                size = flexes[row].clamp(size);
            else if ((rf & FlagHasFlex) != 0)
                size = max(size, float2(0, 0));
            asked[row] = size;
        }
        AllMemoryBarrierWithGroupSync();
    }

    // Top rows (no parent): settle layout and compute World in one step.
    uint topStart = levelStarts[rowLevels];
    uint topEnd = levelStarts[rowLevels + 1];
    World identityWorld = World();
    for (uint at = topStart + thread; at < topEnd; at += LargeWalkers)
    {
        uint row = levelParents[at].range.x;
        uint f = rowFlags[row];
        Rectangle box = (f & FlagFits) != 0 ? centred(asked[row]) : boxes[row];
        settleAndPlaceLarge(identityWorld, row, f, box, keptEdgesLarge(row, f, positions[row], box));
    }
    AllMemoryBarrierWithGroupSync();

    // Single top-down pass: arrange + compose + place fused, 16 warps in parallel.
    for (uint level = 0; level < rowLevels; level++)
    {
        uint startAt = levelStarts[level];
        uint endAt = levelStarts[level + 1];
        for (uint at = startAt + warp; at < endAt; at += warps)
        {
            uint4 e = levelParents[at].range;
            uint row = e.x, first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
            uint pf = rowFlags[row];
            Rectangle parentBox = laidBoxes[row];
            World above = worlds[row].world();
            bool hasScroll = (pf & FlagHasScroll) != 0;
            Scroll scroll = hasScroll ? scrolls[row] : (Scroll)0;

            if ((pf & FlagIsContainer) == 0)
            {
                for (uint k = lane; k < childCount; k += waveSize)
                {
                    uint child = first + childOrder[orderStart + k];
                    placeOwnLarge(above, parentBox, scroll, hasScroll, k, child, rowFlags[child]);
                }
                continue;
            }

            Container container = containers[row];
            if (container.isGrid())
            {
                if (lane == 0)
                    arrangeGridLarge(above, container, parentBox, scroll, hasScroll, first, orderStart, childCount);
            }
            else if (childCount <= waveSize)
            {
                // Single-wave register-cached path: each child is read from global memory exactly once.
                float2 inside = parentBox.size() - container.padding * 2;
                bool active = lane < childCount;
                Kid kid = active ? readKidLarge(container, inside, first + childOrder[orderStart + lane]) : emptyKid();
                bool takes = active && kid.takes != 0;
                float baseAlong = container.along(kid.size);
                float baseRoom = takes ? kid.room(container, baseAlong) : 0.0;
                float along = baseAlong;
                float before = 0.0;

                if (childCount == 1)
                {
                    if (lane == 0 && takes)
                    {
                        float spare = container.along(inside) - baseRoom;
                        if (kid.grow > 0 && spare > 0.001)
                        {
                            along += spare;
                            if (kid.most > 0)
                                along = min(along, kid.most);
                        }
                        float total = kid.room(container, along);
                        before = start(container, parentBox, total);
                    }
                }
                else if (!WaveActiveAnyTrue(kid.grow > 0))
                {
                    float step = takes ? (baseRoom + container.spacing) : 0.0;
                    float prefix = WavePrefixSum(step);
                    if (container.main == AlignStart)
                    {
                        before = -container.along(parentBox.size()) * 0.5 + container.padding + prefix;
                    }
                    else
                    {
                        uint count = WaveActiveCountBits(takes);
                        float total = count > 0 ? (WaveReadLaneAt(prefix + step, waveSize - 1) - container.spacing) : 0.0;
                        before = start(container, parentBox, total) + prefix;
                    }
                }
                else
                {
                    uint count = WaveActiveCountBits(takes);
                    float used = WaveActiveSum(baseRoom);
                    float weights = WaveActiveSum(kid.grow);
                    bool capped = WaveActiveAnyTrue(kid.grow > 0 && kid.most > 0);
                    bool listed = WaveActiveAnyTrue(any(kid.list != 0));

                    float gaps = count > 1 ? container.spacing * (count - 1) : 0;
                    used += gaps;

                    float spare = container.along(inside) - used, free = spare, each = 0;
                    if (weights > 0 && spare > 0.001)
                    {
                        float left = weights;
                        each = free / left;
                        for (uint round = 0; capped && round < 64; round++)
                        {
                            bool hit = kid.grow > 0 && kid.most > 0 && baseAlong + each * kid.grow >= kid.most;
                            float taken = WaveActiveSum(hit ? (kid.most - baseAlong) : 0.0);
                            float stopped = WaveActiveSum(hit ? kid.grow : 0.0);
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

                    if (takes && kid.grow > 0 && each > 0)
                    {
                        along += each * kid.grow;
                        if (kid.most > 0)
                            along = min(along, kid.most);
                    }
                    float room = takes ? kid.room(container, along) : 0.0;
                    float total = used;
                    if (each > 0)
                    {
                        total += spare;
                        if (listed)
                            total = gaps + WaveActiveSum(room);
                    }

                    float step = takes ? (room + container.spacing) : 0.0;
                    before = start(container, parentBox, total) + WavePrefixSum(step);
                }

                if (active)
                {
                    if (!takes)
                        placeOwnLarge(above, parentBox, scroll, hasScroll, lane, kid.row, kid.flags);
                    else
                    {
                        float2 size = container.size(along, container.across(kid.size));
                        float2 atPos = container.size(before + along * 0.5, crossOffset(container, parentBox, container.across(size)));
                        if (container.skew != 0 && !container.isHorizontal())
                            atPos.x -= tan(container.skew) * atPos.y;
                        placeLarge(above, parentBox, scroll, hasScroll, lane, kid.row, kid.flags, centred(size), atPos);
                    }
                }
            }
            else
            {
                // Multi-wave path for wide containers (> 32 children).
                float2 inside = parentBox.size() - container.padding * 2;
                uint count = 0;
                float used = 0, weights = 0;
                bool capped = false, listed = false;
                for (uint base = 0; base < childCount; base += waveSize)
                {
                    uint k = base + lane;
                    bool active = k < childCount;
                    Kid kid = active ? readKidLarge(container, inside, first + childOrder[orderStart + k]) : emptyKid();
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
                            Kid kid = active ? readKidLarge(container, inside, first + childOrder[orderStart + k]) : emptyKid();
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
                            Kid kid = active ? readKidLarge(container, inside, first + childOrder[orderStart + k]) : emptyKid();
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
                    Kid kid = active ? readKidLarge(container, inside, first + childOrder[orderStart + k]) : emptyKid();
                    bool takes = active && kid.takes != 0;
                    float along = takes ? kid.grown(container, each) : 0.0;
                    float room = takes ? kid.room(container, along) : 0.0;
                    float step = takes ? (room + container.spacing) : 0.0;
                    float before = carry + WavePrefixSum(step);
                    carry += WaveActiveSum(step);
                    if (active)
                    {
                        if (!takes)
                            placeOwnLarge(above, parentBox, scroll, hasScroll, k, kid.row, kid.flags);
                        else
                        {
                            float2 size = container.size(along, container.across(kid.size));
                            float2 atPos = container.size(before + along * 0.5, crossOffset(container, parentBox, container.across(size)));
                            if (container.skew != 0 && !container.isHorizontal())
                                atPos.x -= tan(container.skew) * atPos.y;
                            placeLarge(above, parentBox, scroll, hasScroll, k, kid.row, kid.flags, centred(size), atPos);
                        }
                    }
                }
            }
        }
        AllMemoryBarrierWithGroupSync();
    }
}

/// Multi-SM PointerIn + hit-testing across all active rows.
[Pass(over: rowCount)]
void hitLarge(uint r)
{
    uint f = rowFlags[r];
    uint t = f >> 24;
    if (t >= MostTrees)
        t = owners[r];
    if (t >= treeCount)
        return;

    TreeMount tm = trees[t];
    uint first = tm.bases.x;
    if (tm.more.z == 0 || r < first || r >= first + tm.more.w)
        return;

    float2 p = tm.origin.zw;
    Rectangle box = laidBoxes[r];
    World world = worlds[r].world();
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
    pointerIns[r] = pointing;

    if ((f & (FlagHidden | FlagTakesInput)) == FlagTakesInput && t < MostTrees && world.cut.keeps(p) && box.holds(localP))
    {
        uint slot = r - first;
        uint bid = ((min(ranks[r], 0xFFFEu) + 1) << 16) | (slot & 0xFFFFu);
        InterlockedMax(hits[t].x, bid);
    }
}
