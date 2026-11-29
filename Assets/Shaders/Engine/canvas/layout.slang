// Layout (Docs/render-graph.md "Layout on the GPU"): what UI/Systems/Layout/ContainerLayoutSystem.cs does on the CPU.
//
//   askNaturally  a thread a row: its natural size, or the box it was drawn at.
//   layOut        one workgroup that loops the tree's levels itself, a thread a row with children:
//     fit           (deepest first) an auto-sized container fits its children.
//     settleTop     a row under no other keeps the size it asks for, where its position puts it.
//     arrange       (top down) a row gives its children their sizes and places: a stack or grid its own way (grow,
//                   stretch, min and max; one after another, or in cells), any other child keeps the size it asks for
//                   at its position, or sticks to its anchor; a viewport hangs its content.
//
// What needs no order is a pass of its own: a thread alone waits on every load in turn, so the walk only does what the
// tree's order makes it, reads each child once (Kid), and starts with everything it will read already in the cache
// (warm).
//
// It writes `laidBoxes` and `laidPositions` (rows.slang): what every row is drawn in and hit in, read back to the CPU.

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

    /// A size's length along its direction, and across it.
    float along(float2 size) { return isHorizontal() ? size.x : size.y; }
    float across(float2 size) { return isHorizontal() ? size.y : size.x; }

    /// A size from its length along its direction and across it.
    float2 size(float along, float across) { return isHorizontal() ? float2(along, across) : float2(across, along); }
};

/// UiFlex: how a node sizes in its parent's stack.
struct Flex
{
    float2 natural;  // what it asks for before growing or stretching
    float2 min;      // zero: no floor
    float2 max;      // zero or less: no cap
    float grow;      // its share of the room left over along the stack
    uint flags;

    bool exists() { return (flags & 1) != 0; }
    bool stretches() { return (flags & 2) != 0; }

    /// Held inside its min and max; a min beats a max.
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
    float2 point;  // of the parent's box: (0, 0) its top left, (1, 1) its bottom right
    float2 pivot;  // of its own box that goes there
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

/// Dropdown: its list's size while open, zero shut. Its stack makes room for it.
typealias DropdownList = float2;
/// LayoutIgnore: its parent's stack leaves it out.
typealias IgnoresLayout = uint;

[Host] List<Container> containers;
[Host] List<Flex> flexes;
[Host] List<Anchor> anchors;
[Host] List<DropdownList> dropdownLists;
[Host] List<Scroll> scrolls;
[Host] List<IgnoresLayout> ignoresLayout;

// ---- What layout works out ----------------------------------------------------------------------------------------

/// The size a row asks its parent for.
typealias Asked = float2;

List<Asked> asked;

// ---- Sizes --------------------------------------------------------------------------------------------------------

/// What each row asks its parent for, a thread a row: its natural size, or the box it was drawn at, held inside its min
/// and max. An auto-sized container asks for its padding alone; one with children is measured by the walk.
[System]
void askNaturally(Container container, Flex flex, Rectangle drawn, out Asked size)
{
    size = flex.exists() ? flex.natural : drawn.size();
    if (fitsContent(container))
        size = fitted(container, size, float2(0, 0));
    if (flex.exists())
        size = flex.clamp(size);
}

// ---- The walk -----------------------------------------------------------------------------------------------------

/// The threads of the one workgroup that walks the trees.
static const uint Walkers = 64;

/// Every row's walk inputs read by all the threads at once. The walk's own reads go one after another, a level waiting
/// on each, and one that misses the cache takes some 500 cycles against some 130 for one that doesn't.
void warm(uint thread)
{
    uint sum = 0;
    for (uint r = thread; r < rowCount; r += Walkers)
    {
        sum += containers[r].flags + asuint(asked[r].x) + asuint(flexes[r].natural.x) + asuint(flexes[r].max.y)
            + ignoresLayout[r] + asuint(dropdownLists[r].x) + asuint(boxes[r].min.x) + childStarts[r] + childCounts[r]
            + childOrder[r] + asuint(positions[r].x) + asuint(anchors[r].point.x) + asuint(scrolls[r].exists)
            + asuint(laidBoxes[r].min.x);
    }

    // Never true: it only keeps the reads.
    if (sum == 0xdeadbeef)
        DeviceMemoryBarrier();
    AllMemoryBarrierWithGroupSync();
}

[Pass(64, groups: 1)]
void layOut(uint thread)
{
    warm(thread);
    uint row, first;
    for (uint level = rowLevels; level-- > 0;)
    {
        for (uint g = thread; parentAt(level, g, row, first); g += Walkers)
            fit(childrenOf(row, first), row);
        AllMemoryBarrierWithGroupSync();
    }

    for (uint g = thread; parentAt(rowLevels, g, row, first); g += Walkers)
        settleTop(row);
    AllMemoryBarrierWithGroupSync();

    for (uint level = 0; level < rowLevels; level++)
    {
        for (uint g = thread; parentAt(level, g, row, first); g += Walkers)
            arrange(childrenOf(row, first), row);
        AllMemoryBarrierWithGroupSync();
    }
}

/// The rows with children, level by level, then one level more holding the rows under no other
/// (Rendering/Kept/LevelParents.cs): where each starts, then the end.
[Host] List<uint> levelParents;
[Host] List<uint> levelStarts;

/// The `g`th row at `level` of `levelParents`, and where its tree's rows start.
bool parentAt(uint level, uint g, out uint row, out uint first)
{
    row = 0;
    first = 0;
    uint at = levelStarts[level] + g;
    if (at >= levelStarts[level + 1])
        return false;
    row = levelParents[at];
    first = trees[owners[row]].bases.x;
    return true;
}

/// A row's children: a range of its tree's `childOrder`.
struct Family
{
    uint first;  // where the tree's rows start
    uint start;
    uint count;

    uint at(uint k) { return first + childOrder[first + start + k]; }
};

Family childrenOf(uint row, uint first)
{
    Family family;
    family.first = first;
    family.start = childStarts[row];
    family.count = childCounts[row];
    return family;
}

// ---- fit: from the deepest level up -------------------------------------------------------------------------------

/// A row with children, once they have all asked (the deeper ones first): an auto-sized container fits them end to end
/// along its direction with the gaps between, as wide across as the widest, with its padding round them.
void fit(Family children, uint row)
{
    Container container = containers[row];
    bool fits = fitsContent(container), stacks = fits && !container.isGrid();
    uint count = 0;
    float along = 0, across = 0;
    for (uint k = 0; k < children.count; k++)
    {
        uint child = children.at(k);
        float2 size = asked[child];
        if (!stacks || !takesPart(child))
            continue;
        float2 room = roomFor(dropdownLists[child], size, container);
        along += container.along(room);
        across = max(across, container.across(room));
        count++;
    }

    Flex flex = flexes[row];
    float2 size = flex.exists() ? flex.natural : boxes[row].size();
    if (fits)
    {
        if (count > 1)
            along += container.spacing * (count - 1);
        size = fitted(container, size, stacks ? container.size(along, across) : gridSize(container, children));
    }

    if (flex.exists())
        size = flex.clamp(size);
    asked[row] = size;
}

/// Whether it is a container sizing itself to its content, either way.
bool fitsContent(Container container) { return container.exists() && (container.fitsWidth() || container.fitsHeight()); }

/// `size`, taking its content's (with the padding round it) the ways the container fits.
float2 fitted(Container container, float2 size, float2 content)
{
    content += container.padding * 2;
    return float2(container.fitsWidth() ? content.x : size.x, container.fitsHeight() ? content.y : size.y);
}

/// Whether a child takes part in its parent's stack.
bool takesPart(uint child) { return ignoresLayout[child] == 0; }

/// The room a child takes in its stack: its size, and an open dropdown's list.
float2 roomFor(DropdownList list, float2 size, Container stack)
{
    if (all(list == 0))
        return size;
    if (stack.isHorizontal())
        return float2(max(size.x, list.x), size.y);
    return float2(size.x, size.y + list.y + 4);
}

// ---- arrange: sizes and places, from the top down -------------------------------------------------------------------

/// A row's box, and its place in its parent.
void settle(uint row, Rectangle box, float2 at)
{
    laidBoxes[row] = box;
    laidPositions[row] = at;
}

/// A row under no other keeps the size it asks for, where its position puts it.
void settleTop(uint row)
{
    Container container = containers[row];
    Rectangle box = ownBox(row, container, asked[row]);
    settle(row, box, keptEdges(row, container, positions[row], box));
}

/// What a row's children are placed against: its box, and how far it is scrolled.
struct Home
{
    Rectangle box;
    Scroll scroll;

    /// A child settled at `at`; a viewport's content (its first child) hangs from its top edge instead, scrolled up by
    /// its offset, never past either end.
    void place(uint k, uint child, Rectangle own, float2 at)
    {
        if (k == 0 && scroll.exists != 0)
        {
            float room = box.size().y, height = own.size().y;
            at.y = -room * 0.5 + height * 0.5 - clamp(scroll.offset, 0, max(0, height - room));
        }

        settle(child, own, at);
    }

    /// A child no stack or grid arranges: its own box, at its position or stuck to its anchor.
    void placeOnItsOwn(uint k, uint child)
    {
        Container container = containers[child];
        Rectangle own = ownBox(child, container, asked[child]);
        Anchor anchor = anchors[child];
        place(k, child, own, anchor.exists() ? anchored(anchor, own, box) : keptEdges(child, container, positions[child], own));
    }
};

/// Every child gets its box and place: in a stack or grid, its own way; any other on its own.
void arrange(Family children, uint row)
{
    Home home;
    home.box = laidBoxes[row];
    home.scroll = scrolls[row];
    Container container = containers[row];
    if (!container.exists())
    {
        for (uint k = 0; k < children.count; k++)
            home.placeOnItsOwn(k, children.at(k));
    }
    else if (container.isGrid())
        arrangeGrid(container, home, children);
    else
        arrangeStack(container, home, children);
}

/// The box a row has when no stack sizes it: as the UI says, or round the size it asks for when it fits its content.
Rectangle ownBox(uint row, Container container, float2 size) { return fitsContent(container) ? centred(size) : boxes[row]; }

/// Where a row its position puts sits: there, but an auto-sized container that keeps its top (or left) edge moves so
/// that edge stays where the box the UI gave it has it, however it grows.
float2 keptEdges(uint row, Container container, float2 at, Rectangle box)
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

/// A box of this size round its origin.
Rectangle centred(float2 size)
{
    Rectangle box;
    box.min = -size * 0.5;
    box.max = size * 0.5;
    return box;
}

/// Where an anchored row sits: its pivot on the anchor point of its parent's box, moved in by its inset.
float2 anchored(Anchor anchor, Rectangle own, Rectangle parentBox)
{
    float2 size = own.size();
    return parentBox.min + parentBox.size() * anchor.point - size * anchor.pivot + size * 0.5 + anchor.inset;
}

// ---- Stacks -------------------------------------------------------------------------------------------------------

/// What a stack works from, a child: read once.
struct Kid
{
    uint row;
    uint takes;   // part in the stack
    float2 size;  // before growing: what it asks for, stretched across, held inside its min and max
    float2 list;  // an open dropdown's
    float grow;   // its share of the room left over; zero when it doesn't grow, or is at its max already
    float most;   // its max along the stack; zero or less: none

    /// Its length along the stack once grown by `each` a weight.
    float grown(Container stack, float each)
    {
        float along = stack.along(size);
        if (grow <= 0 || each <= 0)
            return along;
        along += each * grow;
        return most > 0 ? min(along, most) : along;
    }

    /// The room it takes along the stack at that length.
    float room(Container stack, float along) { return stack.along(roomFor(list, stack.size(along, stack.across(size)), stack)); }
};

Kid readKid(Container stack, float2 inside, uint row)
{
    Kid kid;
    kid.row = row;
    kid.takes = takesPart(row) ? 1 : 0;
    kid.size = float2(0, 0);
    kid.list = float2(0, 0);
    kid.grow = 0;
    kid.most = 0;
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

/// The children a thread keeps; a stack with more reads the rest again each time round.
static const uint Held = 16;

/// A stack: each child gets its size (its natural size, stretched across and grown along as the stack says, held
/// inside its min and max), then they go end to end from where the stack's alignment starts them.
void arrangeStack(Container stack, Home home, Family children)
{
    float2 inside = home.box.size() - stack.padding * 2;
    Kid kids[Held];
    uint count = 0;
    float used = 0, weights = 0;
    bool capped = false, listed = false;
    for (uint k = 0; k < children.count; k++)
    {
        Kid kid = readKid(stack, inside, children.at(k));
        if (k < Held)
            kids[k] = kid;
        if (kid.takes == 0)
            continue;
        count++;
        used += kid.room(stack, stack.along(kid.size));
        weights += kid.grow;
        capped = capped || (kid.grow > 0 && kid.most > 0);
        listed = listed || any(kid.list != 0);
    }

    float gaps = count > 1 ? stack.spacing * (count - 1) : 0;
    used += gaps;

    // The room left over, shared between the growing children by weight: `each` is what one weight takes. A child that
    // would pass its max stops there and the rest share what it left, round after round.
    float spare = stack.along(inside) - used, free = spare, each = 0;
    if (weights > 0 && spare > 0.001)
    {
        float left = weights;
        each = free / left;
        for (uint round = 0; capped && round < 64; round++)
        {
            float taken = 0, stopped = 0;
            for (uint k = 0; k < children.count; k++)
            {
                Kid kid = k < Held ? kids[k] : readKid(stack, inside, children.at(k));
                if (kid.grow > 0 && kid.most > 0 && stack.along(kid.size) + each * kid.grow >= kid.most)
                {
                    taken += kid.most - stack.along(kid.size);
                    stopped += kid.grow;
                }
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

        // Every growing child stopped short of the room: the stack holds only what they took.
        if (left <= 0)
            spare -= max(free, 0);
    }

    float total = used;
    if (each > 0)
    {
        total += spare;
        // An open list can hide what its child grew by: added up child by child.
        if (listed)
        {
            total = gaps;
            for (uint k = 0; k < children.count; k++)
            {
                Kid kid = k < Held ? kids[k] : readKid(stack, inside, children.at(k));
                if (kid.takes != 0)
                    total += kid.room(stack, kid.grown(stack, each));
            }
        }
    }

    float before = start(stack, home.box, total);
    for (uint k = 0; k < children.count; k++)
    {
        Kid kid = k < Held ? kids[k] : readKid(stack, inside, children.at(k));
        if (kid.takes == 0)
        {
            home.placeOnItsOwn(k, kid.row);
            continue;
        }

        float along = kid.grown(stack, each);
        float2 size = stack.size(along, stack.across(kid.size));
        float2 at = stack.size(before + along * 0.5, crossOffset(stack, home.box, stack.across(size)));
        // A skewed vertical stack flows along its slanted sides: the higher a child sits, the further right.
        if (stack.skew != 0 && !stack.isHorizontal())
            at.x -= tan(stack.skew) * at.y;
        home.place(k, kid.row, centred(size), at);
        before += kid.room(stack, along) + stack.spacing;
    }
}

/// Where the first child starts along the stack, for its main alignment.
float start(Container stack, Rectangle box, float total)
{
    float length = stack.along(box.size());
    if (stack.main == AlignStart)
        return -length * 0.5 + stack.padding;
    if (stack.main == AlignEnd)
        return length * 0.5 - stack.padding - total;
    return -total * 0.5;
}

/// Where a child's centre sits across the stack, for its cross alignment.
float crossOffset(Container stack, Rectangle box, float childAcross)
{
    float room = stack.across(box.size()) - stack.padding * 2;
    if (stack.cross == AlignStart)
        return -room * 0.5 + childAcross * 0.5;
    if (stack.cross == AlignEnd)
        return room * 0.5 - childAcross * 0.5;
    return 0;
}

// ---- Grids ----------------------------------------------------------------------------------------------------------

/// How many columns a grid has: at least one.
uint columnsOf(Container grid) { return max(grid.columns, 1); }

/// A grid's size: each column as wide as its widest child, each row as tall as its tallest, the gaps between.
float2 gridSize(Container grid, Family children)
{
    uint columns = columnsOf(grid), count = 0;
    float height = 0, line = 0;
    for (uint k = 0; k < children.count; k++)
    {
        uint child = children.at(k);
        if (!takesPart(child))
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
        width += columnWidth(children, columns, c);
    if (count % columns != 0)
        height += line;
    if (used > 1)
        width += grid.spacing * (used - 1);
    if (rows > 1)
        height += grid.rowSpacing * (rows - 1);
    return float2(width, height);
}

/// The widest child in column `column`.
float columnWidth(Family children, uint columns, uint column)
{
    float width = 0;
    uint index = 0;
    for (uint k = 0; k < children.count; k++)
    {
        uint child = children.at(k);
        if (takesPart(child) && index++ % columns == column)
            width = max(width, asked[child].x);
    }

    return width;
}

/// The tallest of the `columns` children from the `from`th on: a grid row's height.
float lineHeight(Family children, uint from, uint columns)
{
    float height = 0;
    uint taken = 0;
    for (uint k = from; k < children.count && taken < columns; k++)
    {
        uint child = children.at(k);
        if (!takesPart(child))
            continue;
        height = max(height, asked[child].y);
        taken++;
    }

    return height;
}

/// A grid: every child centred in its cell, the grid placed in the box by its alignments.
void arrangeGrid(Container grid, Home home, Family children)
{
    float2 extent = gridSize(grid, children), size = home.box.size();
    float left = grid.main == AlignStart ? -size.x * 0.5 + grid.padding
        : grid.main == AlignEnd ? size.x * 0.5 - grid.padding - extent.x : -extent.x * 0.5;
    float top = grid.cross == AlignStart ? -size.y * 0.5 + grid.padding
        : grid.cross == AlignEnd ? size.y * 0.5 - grid.padding - extent.y : -extent.y * 0.5;

    uint columns = columnsOf(grid), index = 0;
    float y = top, height = 0, x = left;
    for (uint k = 0; k < children.count; k++)
    {
        uint child = children.at(k);
        if (!takesPart(child))
        {
            home.placeOnItsOwn(k, child);
            continue;
        }

        uint column = index++ % columns;
        if (column == 0)
        {
            y += height + (index > 1 ? grid.rowSpacing : 0);
            height = lineHeight(children, k, columns);
            x = left;
        }

        float width = columnWidth(children, columns, column);
        home.place(k, child, centred(asked[child]), float2(x + width * 0.5, y + height * 0.5));
        x += width + grid.spacing;
    }
}
