// Layout, as systems (Docs/render-graph.md "Layout on the GPU"): what UI/Systems/Layout/ContainerLayoutSystem.cs does
// on the CPU. Two walks over every tree:
//
//   measure  (upwards)    every row works out the size it asks its parent for; an auto-sized container fits its
//                         children, so they go first.
//   arrange  (downwards)  every container gives its children their sizes (grow, stretch, min and max) and places
//                         them, one after another along its direction or in a grid; a row nobody arranges keeps the
//                         size it asks for, and an anchored one sticks to a point of its parent's box.
//
// It writes `laidBoxes` and `laidPositions`, which nothing draws with yet: `checkLayout` compares them with the CPU's.

// ---- What the UI says about layout (UI/Systems/Rendering/UiMirrored.cs) -----------------------------------------

static const uint IsContainer = 1, Horizontal = 2, Grid = 4, AutoWidth = 8, AutoHeight = 16;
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
/// Its box, and its place in its parent, as layout leaves them.
typealias LaidBox = Rectangle;
typealias LaidPosition = float2;

List<Asked> asked;
List<LaidBox> laidBoxes;
List<LaidPosition> laidPositions;

// ---- measure: sizes, from the leaves up ---------------------------------------------------------------------------

/// What each row asks its parent for: its natural size, or the box it was drawn at; an auto-sized container fits its
/// children with its padding round them. Held inside its min and max.
[System(upwards)]
void measure(Container container, Flex flex, DrawnBox drawn, Children children, out Asked size)
{
    size = flex.exists() ? flex.natural : drawn.size();
    if (container.exists() && (container.fitsWidth() || container.fitsHeight()))
    {
        float2 content = (container.isGrid() ? gridSize(container, children) : stackSize(container, children))
            + container.padding * 2;
        if (container.fitsWidth())
            size.x = content.x;
        if (container.fitsHeight())
            size.y = content.y;
    }

    if (flex.exists())
        size = flex.clamp(size);
}

/// Its children end to end along its direction with the gaps between; as wide across as the widest.
float2 stackSize(Container stack, Row parent)
{
    float along = 0, across = 0;
    uint count = 0;
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        float2 room = roomFor(child, child.Get<Asked>(), stack);
        along += stack.along(room);
        across = max(across, stack.across(room));
        count++;
    }

    if (count > 1)
        along += stack.spacing * (count - 1);
    return stack.size(along, across);
}

/// The room a child takes in its stack: its size, and an open dropdown's list.
float2 roomFor(Row child, float2 size, Container stack)
{
    float2 list = child.Get<DropdownList>();
    if (all(list == 0))
        return size;
    if (stack.isHorizontal())
        return float2(max(size.x, list.x), size.y);
    return float2(size.x, size.y + list.y + 4);
}

// ---- arrange: sizes and places, from the top down -------------------------------------------------------------------

/// Every row's box and place. A row its parent's stack arranges already has them, from its parent's turn; any other
/// keeps the size it asks for where its position puts it, or sticks to its anchor. Then a container arranges its
/// children, and a viewport hangs its content from its top edge, as far up as it is scrolled.
[System(downwards)]
void arrange(Row row, Container container, Anchor anchor, Position at, Asked size, Scroll scroll,
    [Parent] Container parent, [Parent] LaidBox parentBox, Children children)
{
    if (!parent.exists() || row.Has<IgnoresLayout>())
    {
        Rectangle own = row.Get<DrawnBox>();
        if (container.exists() && (container.fitsWidth() || container.fitsHeight()))
            own = centred(size);
        row.Set<LaidBox>(own);
        row.Set<LaidPosition>(anchor.exists() ? anchored(anchor, own, parentBox) : at);
    }

    Rectangle box = row.Get<LaidBox>();
    if (container.exists() && container.isGrid())
        arrangeGrid(container, box, children);
    else if (container.exists())
        arrangeStack(container, box, children);
    if (scroll.exists != 0)
        hang(box, scroll.offset, children);
}

/// A viewport's content (its first child) hung from its top edge, scrolled up by `offset`, never past either end.
void hang(Rectangle viewport, float offset, Row parent)
{
    Row content = firstChild(parent);
    if (content.index == NoSlot)
        return;

    float room = viewport.size().y, height = content.Get<LaidBox>().size().y;
    float scrolled = clamp(offset, 0, max(0, height - room));
    float2 place = content.Get<LaidPosition>();
    content.Set<LaidPosition>(float2(place.x, -room * 0.5 + height * 0.5 - scrolled));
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

/// A stack: each child gets its size (its natural size, stretched across and grown along as the stack says, held
/// inside its min and max), then they go end to end from where the stack's alignment starts them.
void arrangeStack(Container stack, Rectangle box, Row parent)
{
    float2 inside = box.size() - stack.padding * 2;
    float used = 0, weights = 0;
    uint count = 0;
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        Flex flex = child.Get<Flex>();
        float2 size = flex.exists() ? flex.natural : child.Get<DrawnBox>().size();
        if (stack.cross == AlignStretch || (flex.exists() && flex.stretches()))
            size = stack.size(stack.along(size), stack.across(inside));
        if (flex.exists())
            size = flex.clamp(size);
        child.Set<LaidBox>(centred(size));
        used += stack.along(roomFor(child, size, stack));
        weights += flex.exists() ? max(flex.grow, 0) : 0;
        count++;
    }

    if (count > 1)
        used += stack.spacing * (count - 1);
    if (weights > 0 && stack.along(inside) > used)
        share(stack, parent, stack.along(inside) - used);

    float total = 0;
    foreach (Row child in parent)
    {
        if (!child.Has<IgnoresLayout>())
            total += stack.along(roomFor(child, child.Get<LaidBox>().size(), stack));
    }

    if (count > 1)
        total += stack.spacing * (count - 1);
    float cursor = start(stack, box, total);
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        float2 size = child.Get<LaidBox>().size();
        float2 place = stack.size(cursor + stack.along(size) * 0.5, crossOffset(stack, box, stack.across(size)));
        // A skewed vertical stack flows along its slanted sides: the higher a child sits, the further right.
        if (stack.skew != 0 && !stack.isHorizontal())
            place.x -= tan(stack.skew) * place.y;
        child.Set<LaidPosition>(place);
        cursor += stack.along(roomFor(child, size, stack)) + stack.spacing;
    }
}

/// Shares `free` room along the stack between its growing children, by weight. A child that would pass its max stops
/// there and the rest share what it left, round after round.
void share(Container stack, Row parent, float free)
{
    for (uint round = 0; round < 64 && free > 0.001; round++)
    {
        float weights = 0;
        foreach (Row child in parent)
        {
            if (grows(child, stack))
                weights += child.Get<Flex>().grow;
        }

        if (weights <= 0)
            return;

        float each = free / weights;
        bool capped = false;
        foreach (Row child in parent)
        {
            if (!grows(child, stack))
                continue;
            Flex flex = child.Get<Flex>();
            float2 size = child.Get<LaidBox>().size();
            float most = stack.along(flex.max), now = stack.along(size);
            if (most > 0 && now + each * flex.grow >= most)
            {
                capped = true;
                free -= max(0, most - now);
                child.Set<LaidBox>(centred(stack.size(max(now, most), stack.across(size))));
            }
        }

        if (capped)
            continue;

        foreach (Row child in parent)
        {
            if (!grows(child, stack))
                continue;
            float2 size = child.Get<LaidBox>().size();
            child.Set<LaidBox>(centred(stack.size(stack.along(size) + each * child.Get<Flex>().grow, stack.across(size))));
        }

        return;
    }
}

/// Still growing: it takes part, has a weight, and hasn't reached its max.
bool grows(Row child, Container stack)
{
    Flex flex = child.Get<Flex>();
    if (child.Has<IgnoresLayout>() || !flex.exists() || flex.grow <= 0)
        return false;
    float most = stack.along(flex.max);
    return !(most > 0 && stack.along(child.Get<LaidBox>().size()) >= most);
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

static const uint MostColumns = 32, MostGridRows = 128;

/// A grid's size: each column as wide as its widest child, each row as tall as its tallest, the gaps between.
float2 gridSize(Container grid, Row parent)
{
    float widths[MostColumns], heights[MostGridRows];
    uint count = measureGrid(grid, parent, widths, heights);
    return gridExtent(grid, count, widths, heights);
}

/// Fills in the column widths and row heights; how many children take part.
uint measureGrid(Container grid, Row parent, out float widths[MostColumns], out float heights[MostGridRows])
{
    for (uint c = 0; c < MostColumns; c++)
        widths[c] = 0;
    for (uint r = 0; r < MostGridRows; r++)
        heights[r] = 0;

    uint columns = clamp(grid.columns, 1, MostColumns), index = 0;
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        float2 size = child.Get<Asked>();
        uint column = index % columns, line = min(index / columns, MostGridRows - 1);
        widths[column] = max(widths[column], size.x);
        heights[line] = max(heights[line], size.y);
        index++;
    }

    return index;
}

float2 gridExtent(Container grid, uint count, float widths[MostColumns], float heights[MostGridRows])
{
    uint columns = clamp(grid.columns, 1, MostColumns);
    uint usedColumns = min(columns, count), rows = min((count + columns - 1) / columns, MostGridRows);
    float2 size = 0;
    for (uint c = 0; c < usedColumns; c++)
        size.x += widths[c];
    for (uint r = 0; r < rows; r++)
        size.y += heights[r];
    if (usedColumns > 1)
        size.x += grid.spacing * (usedColumns - 1);
    if (rows > 1)
        size.y += grid.rowSpacing * (rows - 1);
    return size;
}

/// A grid: every child centred in its cell, the grid placed in the box by its alignments.
void arrangeGrid(Container grid, Rectangle box, Row parent)
{
    float widths[MostColumns], heights[MostGridRows];
    uint count = measureGrid(grid, parent, widths, heights);
    float2 extent = gridExtent(grid, count, widths, heights);
    float2 size = box.size();
    float left = grid.main == AlignStart ? -size.x * 0.5 + grid.padding
        : grid.main == AlignEnd ? size.x * 0.5 - grid.padding - extent.x : -extent.x * 0.5;
    float top = grid.cross == AlignStart ? -size.y * 0.5 + grid.padding
        : grid.cross == AlignEnd ? size.y * 0.5 - grid.padding - extent.y : -extent.y * 0.5;

    uint columns = clamp(grid.columns, 1, MostColumns), index = 0;
    float y = top;
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        uint column = index % columns, line = min(index / columns, MostGridRows - 1);
        if (column == 0 && index > 0)
            y += heights[line - 1] + grid.rowSpacing;
        float x = left + column * grid.spacing;
        for (uint c = 0; c < column; c++)
            x += widths[c];
        child.Set<LaidBox>(centred(child.Get<Asked>()));
        child.Set<LaidPosition>(float2(x + widths[column] * 0.5, y + heights[line] * 0.5));
        index++;
    }
}

// ---- Checking it against the CPU's, until it takes over -------------------------------------------------------------

/// Rows compared, sizes off, places off, mismatches listed; then a row per mismatch: its row in its tree; its tree, and
/// what is off (1 size, 2 place) from bit 16; the GPU's size and place, as half pairs. Read back with XANADU_LAYOUT_CHECK=1 (Rendering/Kept/ResidentTrees.cs).
[Reported] [Size(64)] List<uint4> layoutCheck;

[Pass(over: 64)]
void clearLayoutCheck(uint i)
{
    layoutCheck[i] = uint4(0, 0, 0, 0);
}

/// Every row's laid box and place against the CPU's.
[System]
void checkLayout(Row row, Position at, DrawnBox drawn, LaidPosition laid, LaidBox laidBox, Owner tree)
{
    bool sizeOff = any(abs(laidBox.size() - drawn.size()) > 0.5);
    bool placeOff = any(abs(laid - at) > 0.5);
    InterlockedAdd(layoutCheck[0].x, 1);
    if (sizeOff)
        InterlockedAdd(layoutCheck[0].y, 1);
    if (placeOff)
        InterlockedAdd(layoutCheck[0].z, 1);
    if (!sizeOff && !placeOff)
        return;

    uint listed;
    InterlockedAdd(layoutCheck[0].w, 1, listed);
    if (listed < 63)
        layoutCheck[1 + listed] = uint4(row.index - row.first, tree | ((sizeOff ? 1 : 0) | (placeOff ? 2 : 0)) << 16,
            f32tof16(laidBox.size().x) | f32tof16(laidBox.size().y) << 16, f32tof16(laid.x) | f32tof16(laid.y) << 16);
}
