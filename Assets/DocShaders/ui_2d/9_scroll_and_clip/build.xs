// Step 9: Scrolling and clipping.
// Setting clips[vp] = 1 and scrolls[vp] = { 1, scrollY } turns a fixed container into a scroll viewport:
// child 0 slides up/down and every descendant receives the viewport's cut in worlds[r].world().cut.
import xanadu;
import ui;
import ui.layout;

const uint Items = 10;
const uint Nodes = 7 + Items;   // 0 root, 1 header, 2 body, 3 viewport, 4 contentCol, 5..14 items, 15 scrollbar, 16 footer
const uint ParentLevels = 4;

struct State
{
    uint started;
    uint selected;
    uint hovered;
    float scrollY;
    float targetScroll;
    uint draggingBar;
};

resource State state;

list Position positions[Nodes];
list Rectangle boxes[Nodes];
list Turn turns[Nodes];
list GroupPose groupPoses[Nodes];
list TweenPose tweenPoses[Nodes];
list Opacity opacities[Nodes];
list Clips clips[Nodes];
list TakesInput takesInput[Nodes];
list Hidden hidden[Nodes];
list Owner owners[Nodes];
list Container containers[Nodes];
list Flex flexes[Nodes];
list Anchor anchors[Nodes];
list DropdownList dropdownLists[Nodes];
list Scroll scrolls[Nodes];
list IgnoresLayout ignoresLayout[Nodes];
list uint childOrder[Nodes];
list LevelParent levelParents[5];
list uint levelStarts[ParentLevels + 2];
list Asked asked[Nodes];
list uint rowFlags[Nodes];
list LaidBox laidBoxes[Nodes];
list LaidPosition laidPositions[Nodes];
list LaidWorld worlds[Nodes];

[Screen(960, 540)] inbox Screen view;

LayoutRows treeRows()
{
    LayoutRows r;
    r.positions = positions;
    r.boxes = boxes;
    r.turns = turns;
    r.groupPoses = groupPoses;
    r.tweenPoses = tweenPoses;
    r.opacities = opacities;
    r.clips = clips;
    r.takesInput = takesInput;
    r.hidden = hidden;
    r.owners = owners;
    r.containers = containers;
    r.flexes = flexes;
    r.anchors = anchors;
    r.dropdownLists = dropdownLists;
    r.scrolls = scrolls;
    r.ignoresLayout = ignoresLayout;
    r.childOrder = childOrder;
    r.levelParents = levelParents;
    r.levelStarts = levelStarts;
    r.asked = asked;
    r.rowFlags = rowFlags;
    r.laidBoxes = laidBoxes;
    r.laidPositions = laidPositions;
    r.worlds = worlds;
    return r;
}

Container fixedStack(uint flags, uint main, uint cross, float padding, float spacing)
{
    Container c = (Container)0;
    c.flags = IsContainer | flags;
    c.main = main;
    c.cross = cross;
    c.padding = padding;
    c.spacing = spacing;
    return c;
}

LevelParent makeParent(uint row, uint orderStart, uint count, Container c)
{
    LevelParent lp;
    lp.range = uint4(row, 0, orderStart, count);
    lp.container = packContainer(c);
    return lp;
}

system setup once
{
    State st = state;
    if (st.started == 0)
    {
        st.started = 1;
        st.selected = 2;
        st.scrollY = 0;
        st.targetScroll = 0;
        state = st;
    }

    LayoutRows rows = treeRows();
    for (uint r = 0; r < Nodes; r++)
    {
        clearRow(rows, r);
        containers[r] = (Container)0;
    }

    // 0: Root panel
    positions[0] = float2(480, 270);
    boxes[0] = centred(float2(680, 440));
    containers[0] = fixedStack(0, AlignStart, AlignStretch, 16, 12);

    // 1: Header
    boxes[1] = centred(float2(648, 44));

    // 2: Body row (viewport + scrollbar)
    boxes[2] = centred(float2(648, 280));
    containers[2] = fixedStack(Horizontal, AlignStart, AlignStretch, 0, 10);
    flexes[2] = { float2(648, 280), float2(0), float2(0), 1.0, 3 };

    // 3: Viewport (clips its children; scrolls child 0)
    boxes[3] = centred(float2(600, 280));
    containers[3] = fixedStack(0, AlignStart, AlignStretch, 0, 0);
    flexes[3] = { float2(600, 280), float2(0), float2(0), 1.0, 3 };
    clips[3] = 1;
    scrolls[3] = { 1, st.scrollY };

    // 4: Content column (AutoHeight so it fits all 10 items)
    Container contentCol = Container.stack(0, AlignStart, AlignStretch, 10, 8);
    contentCol.flags &= ~AutoWidth;
    boxes[4] = centred(float2(600, 400));
    containers[4] = contentCol;

    for (uint k = 0; k < Items; k++)
    {
        uint r = 5 + k;
        boxes[r] = centred(float2(580, 52));
        takesInput[r] = 1;
    }

    // 15: Scrollbar track
    boxes[15] = centred(float2(18, 280));
    takesInput[15] = 1;

    // 16: Footer
    boxes[16] = centred(float2(648, 34));

    // Child order: 0->[1,2,16] | 2->[3,15] | 3->[4] | 4->[5..14]
    childOrder[0] = 1; childOrder[1] = 2; childOrder[2] = 16;
    childOrder[3] = 3; childOrder[4] = 15;
    childOrder[5] = 4;
    for (uint k = 0; k < Items; k++)
        childOrder[6 + k] = 5 + k;

    // Levels: 0 (row 0) -> 1 (row 2) -> 2 (row 3) -> 3 (row 4) | Top: row 0
    levelParents[0] = makeParent(0, 0, 3, containers[0]);
    levelParents[1] = makeParent(2, 3, 2, containers[2]);
    levelParents[2] = makeParent(3, 5, 1, containers[3]);
    levelParents[3] = makeParent(4, 6, Items, containers[4]);
    LevelParent top = (LevelParent)0;
    levelParents[4] = top;

    levelStarts[0] = 0;
    levelStarts[1] = 1;
    levelStarts[2] = 2;
    levelStarts[3] = 3;
    levelStarts[4] = 4;
    levelStarts[5] = 5;
}

system prep after setup each r < Nodes
{
    prepRows(treeRows(), r, 1);
}

system layOut after prep each thread < 512 in groups of 512
{
    layOutRows(treeRows(), thread, ParentLevels, 0xFFFFFFFF);
}

system think after layOut once
{
    Screen s = view[0];
    LayoutRows rows = treeRows();
    State st = state;

    float viewH = laidBoxes[3].size().y;
    float contentH = laidBoxes[4].size().y;
    float maxScroll = max(contentH - viewH, 0.0);

    if (rowHolds(rows, 3, s.at) && cursor.wheel != 0)
        st.targetScroll = clamp(st.targetScroll - cursor.wheel * 48.0, 0.0, maxScroll);

    if (s.pressed && rowHolds(rows, 15, s.at))
        st.draggingBar = 1;
    if (st.draggingBar != 0)
    {
        Rectangle barBox = laidBoxes[15];
        float2 lp = pointedAt(worlds[15].world(), s.at, barBox.size()).local;
        float f = saturate((lp.y - barBox.min.y) / max(barBox.size().y, 1.0));
        st.targetScroll = f * maxScroll;
        st.scrollY = st.targetScroll;
        if (!s.held)
            st.draggingBar = 0;
    }

    st.targetScroll = clamp(st.targetScroll, 0.0, maxScroll);
    st.scrollY = damped(st.scrollY, st.targetScroll, 18.0, dt);

    uint hit = 0;
    for (uint r = Nodes; r-- > 0;)
    {
        if (takesInput[r] != 0 && rowHolds(rows, r, s.at))
        {
            hit = r;
            break;
        }
    }
    st.hovered = hit;

    if (s.released && hit >= 5 && hit < 5 + Items && rowHolds(rows, hit, s.pressedAt))
        st.selected = hit - 5;

    state = st;
}

system backdrop after think once
{
    ItemVertex corner(uint n) => view[0].quad(item.corner(n), Rect(float2(0), view[0].size));
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge float4(0.08, 0.09, 0.12, 1) into frame;
    }
}

system panels after backdrop each r < Nodes
{
    ItemVertex corner(uint n)
    {
        ItemVertex v = item.corner(n);
        Rectangle box = laidBoxes[r];
        float2 world2 = worlds[r].world().place.apply(lerp(box.min, box.max, v.uv));
        v.position = view[0].target(world2);
        v.local = (v.uv - 0.5) * box.size();
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge panelLook(i) into frame;
    }
}

float4 panelLook(ItemInput i)
{
    if (copy == 2 || copy == 4)
        return colours.transparent;

    Rectangle box = laidBoxes[copy];
    float2 size = box.size();
    let w = worlds[copy].world();
    float2 treeP = w.place.apply(i.local + box.centre());
    if (!w.cut.keeps(treeP))
        return colours.transparent;

    State st = state;
    float aa = 1.0 / max(view[0].scale, 1e-3);
    colour accent = colours.oklch(0.75, 0.18, float(st.selected) / float(Items));

    if (copy == 15)
    {
        float viewH = laidBoxes[3].size().y;
        float contentH = max(laidBoxes[4].size().y, viewH);
        float maxScroll = max(contentH - viewH, 1.0);
        float thumbH = max(size.y * (viewH / contentH), 28.0);
        float thumbY = lerp(-size.y * 0.5 + thumbH * 0.5, size.y * 0.5 - thumbH * 0.5, saturate(st.scrollY / maxScroll));
        colour c = colours.transparent;
        c.paint(Box(size, size.x * 0.5).filled(i.local, aa), colour(0.14, 0.17, 0.23));
        c.paint(Box(float2(size.x - 4, thumbH), (size.x - 4) * 0.5).moved(float2(0, thumbY)).filled(i.local, aa),
            st.hovered == 15 || st.draggingBar != 0 ? accent.brightened(1.2) : colour(0.45, 0.52, 0.65));
        return c;
    }

    Measured shape = Box(size, copy == 0 ? 16 : copy == 3 ? 12 : 10).measured(i.local);
    colour fill = colour(0.16, 0.19, 0.25);
    if (copy == 0) fill = colour(0.13, 0.15, 0.20);
    else if (copy == 1) fill = colour(0.18, 0.22, 0.30);
    else if (copy == 3) fill = colour(0.10, 0.12, 0.16);
    else if (copy == 16) fill = colour(0.14, 0.16, 0.22);
    else if (copy >= 5 && copy < 5 + Items)
    {
        uint idx = copy - 5;
        bool sel = idx == st.selected;
        bool hov = st.hovered == copy;
        fill = sel ? accent.tinted(colour(0.12, 0.14, 0.18), 0.45) : colour(0.17, 0.20, 0.27);
        if (hov)
            fill = fill.brightened(1.22);
    }

    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);
    bool selItem = copy >= 5 && copy < 5 + Items && (copy - 5) == st.selected;
    bool hovItem = takesInput[copy] != 0 && st.hovered == copy;
    colour rim = selItem ? accent : hovItem ? colour(1.0, 0.86, 0.38) : fill.brightened(1.32);
    c.paint(shape.outlined(selItem || hovItem ? 2 : 1.2, aa), rim);

    if (copy == 1)
        c.paint(Label(text("SCROLL OR DRAG BAR").sans(), 16).filled(i.local, aa), colours.white);
    else if (copy == 16)
    {
        Text msg = text("SELECTED ROW ");
        msg.append(st.selected + 1);
        c.paint(Label(msg.sans(), 14).filled(i.local, aa), accent.brightened(1.3));
    }
    else if (copy >= 5 && copy < 5 + Items)
    {
        uint idx = copy - 5;
        colour swatch = colours.oklch(0.70, 0.18, float(idx) / float(Items));
        c.paint(Circle(12).moved(float2(-size.x * 0.5 + 26, 0)).filled(i.local, aa), swatch);
        Text label = text("PRESET ITEM ");
        label.append(idx + 1);
        c.paint(Label(label.sans(), 15).moved(float2(-size.x * 0.5 + 110, 0)).filled(i.local, aa), colours.white);
    }
    return c.withAlpha(c.a * w.fade);
}
