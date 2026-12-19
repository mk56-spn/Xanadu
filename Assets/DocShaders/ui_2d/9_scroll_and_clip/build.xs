// Step 9: Scrolling and clipping.
// Setting tree.clips[vp] = 1 and tree.scrolls[vp] = Scroll.vertical(scrollY) turns a fixed container into a scroll viewport:
// child 0 slides up/down and tree.keeps(r, i.local) clips every descendant to the viewport's cut.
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
    tree.size(0, float2(680, 440));
    tree.containers[0] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 16, 12);

    // 1: Header
    tree.size(1, float2(648, 44));

    // 2: Body row (viewport + scrollbar)
    tree.flex(2, float2(648, 280));
    tree.containers[2] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 0, 10);

    // 3: Viewport (clips its children; scrolls child 0)
    tree.flex(3, float2(600, 280));
    tree.containers[3] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 0, 0);
    tree.clips[3] = 1;
    tree.scrolls[3] = Scroll.vertical(st.scrollY);

    // 4: Content column (AutoHeight so it fits all 10 items)
    Container contentCol = Container.stack(Vertical, AlignStart, AlignStretch, 10, 8);
    contentCol.flags &= ~AutoWidth;
    tree.size(4, float2(600, 400));
    tree.containers[4] = contentCol;

    for (uint k = 0; k < Items; k++)
    {
        uint r = 5 + k;
        tree.size(r, float2(580, 52));
        tree.takesInput[r] = 1;
    }

    // 15: Scrollbar track
    tree.size(15, float2(18, 280));
    tree.takesInput[15] = 1;

    // 16: Footer
    tree.size(16, float2(648, 34));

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

tree.run() after setup;

system update after tree_run once
{
    State st = state;

    float viewH = tree.laidBoxes[3].size().y;
    float contentH = tree.laidBoxes[4].size().y;
    float maxScroll = max(contentH - viewH, 0.0);

    if (tree.holds(3, view.at) && cursor.wheel != 0)
        st.targetScroll = clamp(st.targetScroll - cursor.wheel * 48.0, 0.0, maxScroll);

    if (view.pressed && tree.holds(15, view.at))
        st.draggingBar = 1;
    if (st.draggingBar != 0)
    {
        st.targetScroll = tree.fraction(15, view.at).y * maxScroll;
        st.scrollY = st.targetScroll;
        if (!view.held)
            st.draggingBar = 0;
    }

    st.targetScroll = clamp(st.targetScroll, 0.0, maxScroll);
    st.scrollY = damped(st.scrollY, st.targetScroll, 18.0, dt);

    uint hit = tree.pick(view.at);
    st.hovered = hit;

    if (view.released && hit >= 5 && hit < 5 + Items && tree.holds(hit, view.pressedAt))
        st.selected = hit - 5;

    state = st;
}

system backdrop after update once
{
    ItemVertex corner(uint n) => view.quad(item.corner(n), view.rect);
    raster quad of corner

    each fragment i
    {
        merge float4(0.08, 0.09, 0.12, 1) into frame;
    }
}

system panels after backdrop each r < Nodes
{
    ItemVertex corner(uint n)
    {
        ItemVertex v = item.corner(n);
        return view.placed(v, tree.corner(r, v.uv), tree.laidBoxes[r].size());
    }
    raster quad of corner

    each fragment i
    {
        if (r == 2 || r == 4 || !tree.keeps(r, i.local))
            merge colours.transparent into frame;

        float2 size = tree.laidBoxes[r].size();
        State st = state;
        float aa = view.aa;
        colour accent = colours.oklch(0.75, 0.18, float(st.selected) / float(Items));

        if (r == 15)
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
            merge c into frame;
        }

        Measured shape = Box(size, r == 0 ? 16 : r == 3 ? 12 : 10).measured(i.local);
        colour fill = colour(0.16, 0.19, 0.25);
        if (r == 0) fill = colour(0.13, 0.15, 0.20);
        else if (r == 1) fill = colour(0.18, 0.22, 0.30);
        else if (r == 3) fill = colour(0.10, 0.12, 0.16);
        else if (r == 16) fill = colour(0.14, 0.16, 0.22);
        else if (r >= 5 && r < 5 + Items)
        {
            uint idx = r - 5;
            bool sel = idx == st.selected;
            bool hov = st.hovered == r;
            fill = sel ? accent.tinted(colour(0.12, 0.14, 0.18), 0.45) : colour(0.17, 0.20, 0.27);
            if (hov)
                fill = fill.brightened(1.22);
        }

        colour c = colours.transparent;
        c.paint(shape.filled(aa), fill);
        bool selItem = r >= 5 && r < 5 + Items && (r - 5) == st.selected;
        bool hovItem = tree.takesInput[r] != 0 && st.hovered == r;
        colour rim = selItem ? accent : hovItem ? colour(1.0, 0.86, 0.38) : fill.brightened(1.32);
        c.paint(shape.outlined(selItem || hovItem ? 2 : 1.2, aa), rim);

        if (r == 1)
            c.paint(Label(text("SCROLL OR DRAG BAR").sans(), 16).filled(i.local, aa), colours.white);
        else if (r == 16)
            c.paint(Label(text("SELECTED ROW ").appended(st.selected + 1).sans(), 14).filled(i.local, aa), accent.brightened(1.3));
        else if (r >= 5 && r < 5 + Items)
        {
            uint idx = r - 5;
            colour swatch = colours.oklch(0.70, 0.18, float(idx) / float(Items));
            c.paint(Circle(12).moved(float2(-size.x * 0.5 + 26, 0)).filled(i.local, aa), swatch);
            c.paint(Label(text("PRESET ITEM ").appended(idx + 1).sans(), 15).moved(float2(-size.x * 0.5 + 110, 0)).filled(i.local, aa), colours.white);
        }
        merge c.withAlpha(c.a * tree.worlds[r].world().fade) into frame;
    }
}
