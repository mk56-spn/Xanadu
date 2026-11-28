// Layout, as systems (Docs/render-graph.md "Layout on the GPU"): what UI/Systems/Layout/ContainerLayoutSystem.cs does
// on the CPU. A pass over every row, then two walks over the rows with children:
//
//   askNaturally          every row asks for its natural size, or the box it was drawn at.
//   measure  (upwards)    an auto-sized container fits its children instead, so they go first.
//   placeTops             a row under no other keeps the size it asks for, where its position puts it.
//   arrange  (downwards)  every row gives its children their sizes and places: a stack or grid its own way (grow,
//                         stretch, min and max; one after another, or in cells), any other child keeps the size it
//                         asks for at its position, or sticks to its anchor; a viewport hangs its content.
//
// The walks work through each row's children together (children.slang), so a list of thousands costs little more
// than a short one.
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

/// What each row asks its parent for: its natural size, or the box it was drawn at, held inside its min and max. An
/// auto-sized container with no children asks for its padding alone; one with children is measured next.
[System]
void askNaturally(Row row, Container container, Flex flex, DrawnBox drawn, out Asked size)
{
    size = flex.exists() ? flex.natural : drawn.size();
    if (fitsContent(container) && childCount(row) == 0)
        size = fitted(container, size, float2(0, 0));
    if (flex.exists())
        size = flex.clamp(size);
}

/// An auto-sized container fits its children with its padding round them; held inside its min and max.
[System(upwards, together)]
void measure(Container container, Flex flex, Children children, inout Asked size)
{
    if (!fitsContent(container))
        return;
    float2 content = container.isGrid() ? gridSize(container, children) : stackSize(container, children);
    size = fitted(container, flex.exists() ? flex.natural : size, content);
    if (flex.exists())
        size = flex.clamp(size);
}

/// Whether it is a container sizing itself to its content, either way.
bool fitsContent(Container container) { return container.exists() && (container.fitsWidth() || container.fitsHeight()); }

/// `size`, taking its content's (with the padding round it) the ways the container fits.
float2 fitted(Container container, float2 size, float2 content)
{
    content += container.padding * 2;
    return float2(container.fitsWidth() ? content.x : size.x, container.fitsHeight() ? content.y : size.y);
}

/// Its children end to end along its direction with the gaps between; as wide across as the widest.
float2 stackSize(Container stack, Row parent)
{
    uint count = uint(sumOverChildren(parent, Taking()));
    float along = sumOverChildren(parent, AskedAlong(stack));
    if (count > 1)
        along += stack.spacing * (count - 1);
    return stack.size(along, mostOverChildren(parent, AskedAcross(stack)));
}

/// Whether a child takes part in its parent's stack.
bool takesPart(Row child) { return !child.Has<IgnoresLayout>(); }

/// One for each child that takes part.
struct Taking : IPerChild
{
    float value(Row child) { return takesPart(child) ? 1 : 0; }
};

/// The room a child asks for, along its parent's stack and across it.
struct AskedAlong : IPerChild
{
    Container stack;
    __init(Container stack) { this.stack = stack; }
    float value(Row child) { return takesPart(child) ? stack.along(roomFor(child, child.Get<Asked>(), stack)) : 0; }
};

struct AskedAcross : IPerChild
{
    Container stack;
    __init(Container stack) { this.stack = stack; }
    float value(Row child) { return takesPart(child) ? stack.across(roomFor(child, child.Get<Asked>(), stack)) : 0; }
};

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

/// A row under no other keeps the size it asks for, where its position puts it.
[System]
void placeTops(Row row, Container container, Position at, Asked size, out LaidBox box, out LaidPosition place)
{
    box = ownBox(row, container, size);
    place = parentOf(row) == NoSlot ? at : row.Get<LaidPosition>();
}

/// Every row's children get their boxes and places: in a stack or grid, its own way; any other keeps the size it asks
/// for at its position, or sticks to its anchor. A viewport then hangs its content from its top edge, as far up as it
/// is scrolled.
[System(downwards, together)]
void arrange(Container container, LaidBox box, Scroll scroll, Children children)
{
    eachChild(children, OnItsOwn(container, box));
    if (container.exists() && container.isGrid())
        arrangeGrid(container, box, children);
    else if (container.exists())
        arrangeStack(container, box, children);
    if (scroll.exists != 0)
        hang(box, scroll.offset, children);
}

/// The box a row has when no stack sizes it: as drawn, or round the size it asks for when it fits its content.
Rectangle ownBox(Row row, Container container, float2 size) { return fitsContent(container) ? centred(size) : row.Get<DrawnBox>(); }

/// A child no stack or grid of its parent's arranges: its own box, at its position or stuck to its anchor.
struct OnItsOwn : IEachChild
{
    Container parent;
    Rectangle parentBox;
    __init(Container parent, Rectangle parentBox) { this.parent = parent; this.parentBox = parentBox; }

    void visit(Row child)
    {
        if (parent.exists() && takesPart(child))
            return;
        Rectangle own = ownBox(child, child.Get<Container>(), child.Get<Asked>());
        Anchor anchor = child.Get<Anchor>();
        child.Set<LaidBox>(own);
        child.Set<LaidPosition>(anchor.exists() ? anchored(anchor, own, parentBox) : child.Get<Position>());
    }
};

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
    eachChild(parent, Natural(stack, inside));

    uint count = uint(sumOverChildren(parent, Taking()));
    float gaps = count > 1 ? stack.spacing * (count - 1) : 0;
    float used = sumOverChildren(parent, LaidAlong(stack)) + gaps;
    if (sumOverChildren(parent, Weight(stack)) > 0 && stack.along(inside) > used)
        share(stack, parent, stack.along(inside) - used);

    float total = sumOverChildren(parent, LaidAlong(stack)) + gaps;
    inOrder(parent, OneAfterAnother(stack, box, start(stack, box, total)));
}

/// A child's size before growing: natural (or as drawn), stretched across when the stack or it says so, held inside
/// its min and max.
struct Natural : IEachChild
{
    Container stack;
    float2 inside;
    __init(Container stack, float2 inside) { this.stack = stack; this.inside = inside; }

    void visit(Row child)
    {
        if (!takesPart(child))
            return;
        Flex flex = child.Get<Flex>();
        float2 size = flex.exists() ? flex.natural : child.Get<DrawnBox>().size();
        if (stack.cross == AlignStretch || (flex.exists() && flex.stretches()))
            size = stack.size(stack.along(size), stack.across(inside));
        if (flex.exists())
            size = flex.clamp(size);
        child.Set<LaidBox>(centred(size));
    }
};

/// The room a child takes along the stack, as laid so far.
struct LaidAlong : IPerChild
{
    Container stack;
    __init(Container stack) { this.stack = stack; }
    float value(Row child) { return takesPart(child) ? stack.along(roomFor(child, child.Get<LaidBox>().size(), stack)) : 0; }
};

/// Each child after the ones before it, the gap between each, centred across as the stack aligns them.
struct OneAfterAnother : IInOrder
{
    Container stack;
    Rectangle box;
    float start;
    __init(Container stack, Rectangle box, float start) { this.stack = stack; this.box = box; this.start = start; }

    float length(Row child)
    {
        return takesPart(child) ? stack.along(roomFor(child, child.Get<LaidBox>().size(), stack)) + stack.spacing : 0;
    }

    void visit(Row child, float before)
    {
        if (!takesPart(child))
            return;
        float2 size = child.Get<LaidBox>().size();
        float2 place = stack.size(start + before + stack.along(size) * 0.5, crossOffset(stack, box, stack.across(size)));
        // A skewed vertical stack flows along its slanted sides: the higher a child sits, the further right.
        if (stack.skew != 0 && !stack.isHorizontal())
            place.x -= tan(stack.skew) * place.y;
        child.Set<LaidPosition>(place);
    }
};

/// Shares `free` room along the stack between its growing children, by weight. A child that would pass its max stops
/// there and the rest share what it left, round after round.
void share(Container stack, Row parent, float free)
{
    for (uint round = 0; round < 64 && free > 0.001; round++)
    {
        float weights = sumOverChildren(parent, Weight(stack));
        if (weights <= 0)
            return;

        float each = free / weights;
        if (sumOverChildren(parent, WouldPassMax(stack, each)) > 0)
        {
            free -= sumOverChildren(parent, StopAtMax(stack, each));
            AllMemoryBarrierWithGroupSync();
            continue;
        }

        eachChild(parent, Grow(stack, each));
        return;
    }
}

/// A growing child's weight: it takes part, grows, and hasn't reached its max.
struct Weight : IPerChild
{
    Container stack;
    __init(Container stack) { this.stack = stack; }

    float value(Row child)
    {
        Flex flex = child.Get<Flex>();
        if (!takesPart(child) || !flex.exists() || flex.grow <= 0)
            return 0;
        float most = stack.along(flex.max);
        return most > 0 && stack.along(child.Get<LaidBox>().size()) >= most ? 0 : flex.grow;
    }
};

/// One for a growing child that its share would take past its max.
struct WouldPassMax : IPerChild
{
    Container stack;
    float each;
    __init(Container stack, float each) { this.stack = stack; this.each = each; }

    float value(Row child)
    {
        float grow = Weight(stack).value(child), most = stack.along(child.Get<Flex>().max);
        return grow > 0 && most > 0 && stack.along(child.Get<LaidBox>().size()) + each * grow >= most ? 1 : 0;
    }
};

/// Such a child stopped at its max; its value is the room it took.
struct StopAtMax : IPerChild
{
    Container stack;
    float each;
    __init(Container stack, float each) { this.stack = stack; this.each = each; }

    float value(Row child)
    {
        if (WouldPassMax(stack, each).value(child) == 0)
            return 0;
        float2 size = child.Get<LaidBox>().size();
        float most = stack.along(child.Get<Flex>().max), now = stack.along(size);
        child.Set<LaidBox>(centred(stack.size(max(now, most), stack.across(size))));
        return max(0, most - now);
    }
};

/// Every growing child given its share.
struct Grow : IEachChild
{
    Container stack;
    float each;
    __init(Container stack, float each) { this.stack = stack; this.each = each; }

    void visit(Row child)
    {
        float grow = Weight(stack).value(child);
        if (grow <= 0)
            return;
        float2 size = child.Get<LaidBox>().size();
        child.Set<LaidBox>(centred(stack.size(stack.along(size) + each * grow, stack.across(size))));
    }
};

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
float2 gridSize(Container grid, Row parent)
{
    uint columns = columnsOf(grid), count = 0;
    float height = 0, line = 0;
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        line = max(line, child.Get<Asked>().y);
        if (++count % columns == 0)
        {
            height += line;
            line = 0;
        }
    }

    uint rows = (count + columns - 1) / columns, used = min(columns, count);
    float width = 0;
    for (uint c = 0; c < used; c++)
        width += columnWidth(parent, columns, c);
    if (count % columns != 0)
        height += line;
    if (used > 1)
        width += grid.spacing * (used - 1);
    if (rows > 1)
        height += grid.rowSpacing * (rows - 1);
    return float2(width, height);
}

/// The widest child in column `column`.
float columnWidth(Row parent, uint columns, uint column)
{
    float width = 0;
    uint index = 0;
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        if (index++ % columns == column)
            width = max(width, child.Get<Asked>().x);
    }

    return width;
}

/// The tallest of the `columns` children from `first` on: a grid row's height.
float lineHeight(Row first, uint columns)
{
    float height = 0;
    uint taken = 0;
    for (Row child = first; child.index != NoSlot && taken < columns; child = nextSibling(child))
    {
        if (child.Has<IgnoresLayout>())
            continue;
        height = max(height, child.Get<Asked>().y);
        taken++;
    }

    return height;
}

/// A grid: every child centred in its cell, the grid placed in the box by its alignments.
void arrangeGrid(Container grid, Rectangle box, Row parent)
{
    float2 extent = gridSize(grid, parent), size = box.size();
    float left = grid.main == AlignStart ? -size.x * 0.5 + grid.padding
        : grid.main == AlignEnd ? size.x * 0.5 - grid.padding - extent.x : -extent.x * 0.5;
    float top = grid.cross == AlignStart ? -size.y * 0.5 + grid.padding
        : grid.cross == AlignEnd ? size.y * 0.5 - grid.padding - extent.y : -extent.y * 0.5;

    uint columns = columnsOf(grid), index = 0;
    float y = top, height = 0, x = left;
    foreach (Row child in parent)
    {
        if (child.Has<IgnoresLayout>())
            continue;
        uint column = index++ % columns;
        if (column == 0)
        {
            y += height + (index > 1 ? grid.rowSpacing : 0);
            height = lineHeight(child, columns);
            x = left;
        }

        float width = columnWidth(parent, columns, column);
        child.Set<LaidBox>(centred(child.Get<Asked>()));
        child.Set<LaidPosition>(float2(x + width * 0.5, y + height * 0.5));
        x += width + grid.spacing;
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
