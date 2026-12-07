// Step 9: Scrolling and clipping.
// Setting tree.clips[vp] = 1 and tree.scrolls[vp] = { 1, scrollY } turns a fixed container into a scroll viewport:
// child 0 slides up/down and every descendant receives the viewport's cut in tree.worlds[r].world().cut.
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

block LayoutRows tree[Nodes, ParentLevels];

[Screen(960, 540)] inbox Screen view;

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

    for (uint r = 0; r < Nodes; r++)
        tree.clear(r);

    // 0: Root panel
    tree.positions[0] = float2(480, 270);
    tree.boxes[0] = centred(float2(680, 440));
    tree.containers[0] = Container.fixedStack(0, AlignStart, AlignStretch, 16, 12);

    // 1: Header
    tree.boxes[1] = centred(float2(648, 44));

    // 2: Body row (viewport + scrollbar)
    tree.boxes[2] = centred(float2(648, 280));
    tree.containers[2] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 0, 10);
    tree.flexes[2] = Flex.grows(float2(648, 280));

    // 3: Viewport (clips its children; scrolls child 0)
    tree.boxes[3] = centred(float2(600, 280));
    tree.containers[3] = Container.fixedStack(0, AlignStart, AlignStretch, 0, 0);
    tree.flexes[3] = Flex.grows(float2(600, 280));
    tree.clips[3] = 1;
    tree.scrolls[3] = { 1, st.scrollY };

    // 4: Content column (AutoHeight so it fits all 10 items)
    Container contentCol = Container.stack(0, AlignStart, AlignStretch, 10, 8);
    contentCol.flags &= ~AutoWidth;
    tree.boxes[4] = centred(float2(600, 400));
    tree.containers[4] = contentCol;

    for (uint k = 0; k < Items; k++)
    {
        uint r = 5 + k;
        tree.boxes[r] = centred(float2(580, 52));
        tree.takesInput[r] = 1;
    }

    // 15: Scrollbar track
    tree.boxes[15] = centred(float2(18, 280));
    tree.takesInput[15] = 1;

    // 16: Footer
    tree.boxes[16] = centred(float2(648, 34));

    // The tree: 0 holds 1, 2, 16 | 2 holds 3, 15 | 3 holds 4 | 4 holds the items 5..14
    tree.parents[1] = 0;
    tree.parents[2] = 0;
    tree.parents[16] = 0;
    tree.parents[3] = 2;
    tree.parents[15] = 2;
    tree.parents[4] = 3;
    for (uint k = 0; k < Items; k++)
        tree.parents[5 + k] = 4;
    tree.shape();
}

system prep after setup each r < Nodes
{
    tree.prep(r);
}

system layOut after prep each thread < 512 in groups of 512
{
    tree.layOut(thread);
}

system think after layOut once
{
    Screen s = view[0];
    State st = state;

    float viewH = tree.laidBoxes[3].size().y;
    float contentH = tree.laidBoxes[4].size().y;
    float maxScroll = max(contentH - viewH, 0.0);

    if (tree.holds(3, s.at) && cursor.wheel != 0)
        st.targetScroll = clamp(st.targetScroll - cursor.wheel * 48.0, 0.0, maxScroll);

    if (s.pressed && tree.holds(15, s.at))
        st.draggingBar = 1;
    if (st.draggingBar != 0)
    {
        Rectangle barBox = tree.laidBoxes[15];
        float f = saturate((tree.local(15, s.at).y - barBox.min.y) / max(barBox.size().y, 1.0));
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
        if (tree.takesInput[r] != 0 && tree.holds(r, s.at))
        {
            hit = r;
            break;
        }
    }
    st.hovered = hit;

    if (s.released && hit >= 5 && hit < 5 + Items && tree.holds(hit, s.pressedAt))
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
        return view[0].placed(v, tree.corner(r, v.uv), tree.laidBoxes[r].size());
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

    Rectangle box = tree.laidBoxes[copy];
    float2 size = box.size();
    let w = tree.worlds[copy].world();
    float2 treeP = w.place.apply(i.local + box.centre());
    if (!w.cut.keeps(treeP))
        return colours.transparent;

    State st = state;
    float aa = 1.0 / max(view[0].scale, 1e-3);
    colour accent = colours.oklch(0.75, 0.18, float(st.selected) / float(Items));

    if (copy == 15)
    {
        float viewH = tree.laidBoxes[3].size().y;
        float contentH = max(tree.laidBoxes[4].size().y, viewH);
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
    bool hovItem = tree.takesInput[copy] != 0 && st.hovered == copy;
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
