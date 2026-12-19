// Step 8: Hit-testing a laid-out tree.
// tree.pick(view.at) walks back-to-front through rows with takesInput, testing laid boxes, transforms, and clips;
// tree.along(r, view.at) turns the pointer into a 0..1 place across the row's laid box (tree.local gives its own pixels).
import xanadu;
import ui;
import ui.layout;

const uint Nodes = 18;
const uint ParentLevels = 3;

struct State
{
    uint started;
    uint hovered;
    uint dragging;
    uint pickedSwatch;
    uint compact;
    uint outline;
    float radius;
    uint resets;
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
        st.pickedSwatch = 2;
        st.outline = 1;
        st.radius = 0.45;
        state = st;
    }

    for (uint r = 0; r < Nodes; r++)
        tree.clear(r);

    float pad = st.compact != 0 ? 8 : 18;
    float gap = st.compact != 0 ? 6 : 12;

    tree.positions[0] = float2(480, 270);
    tree.size(0, float2(820, 440));
    tree.containers[0] = Container.fixedStack(Vertical, AlignStart, AlignStretch, pad, gap);

    tree.size(1, float2(788, 50));
    tree.containers[1] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 8, 8);
    tree.flex(4, float2(140, 34), 1.0, float2(100, 0));
    tree.size(5, float2(96, 34));
    tree.size(6, float2(96, 34));
    tree.takesInput[5] = 1;
    tree.takesInput[6] = 1;

    tree.flex(2, float2(788, 220));
    tree.containers[2] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 0, gap);

    tree.size(7, float2(226, 220));
    tree.containers[7] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 12, gap);
    tree.size(9, float2(202, 42));
    tree.size(10, float2(202, 42));
    tree.size(11, float2(202, 46));
    tree.takesInput[9] = 1;
    tree.takesInput[10] = 1;
    tree.takesInput[11] = 1;

    tree.flex(8, float2(400, 220));
    tree.containers[8] = Container.grid(3, AlignCenter, pad, gap, gap, AlignCenter);
    for (uint s = 0; s < 6; s++)
    {
        tree.size(12 + s, float2(144, 112));
        tree.takesInput[12 + s] = 1;
    }

    tree.size(3, float2(788, 36));

    // The tree: 0 holds 1, 2, 3 | 1 holds 4, 5, 6 | 2 holds 7, 8 | 7 holds 9, 10, 11 | 8 holds the swatches 12..17
    for (uint r = 1; r <= 3; r++)
        tree.parents[r] = 0;
    for (uint r = 4; r <= 6; r++)
        tree.parents[r] = 1;
    tree.parents[7] = 2;
    tree.parents[8] = 2;
    for (uint r = 9; r <= 11; r++)
        tree.parents[r] = 7;
    for (uint s = 0; s < 6; s++)
        tree.parents[12 + s] = 8;
    tree.shape();
}

tree.run() after setup;

system update after tree_run once
{
    State st = state;

    uint hit = tree.pick(view.at);
    st.hovered = hit;

    if (view.pressed && hit == 11)
        st.dragging = 1;
    if (st.dragging != 0)
    {
        st.radius = tree.along(11, view.at);
        if (!view.held)
            st.dragging = 0;
    }

    if (view.released && hit != 0 && tree.holds(hit, view.pressedAt))
    {
        if (hit == 5)
        {
            st.pickedSwatch = (st.pickedSwatch + 1) % 6;
        }
        else if (hit == 6)
        {
            st.pickedSwatch = 2;
            st.compact = 0;
            st.outline = 1;
            st.radius = 0.45;
            st.resets += 1;
        }
        else if (hit == 9)
        {
            st.compact = st.compact == 0 ? 1 : 0;
        }
        else if (hit == 10)
        {
            st.outline = st.outline == 0 ? 1 : 0;
        }
        else if (hit >= 12)
        {
            st.pickedSwatch = hit - 12;
        }
    }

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
        if (r == 2)
            merge colours.transparent into frame;

        State st = state;
        float2 size = tree.laidBoxes[r].size();
        float aa = view.aa;
        bool hov = tree.takesInput[r] != 0 && st.hovered == r;
        colour accent = colours.oklch(0.74, 0.18, float(st.pickedSwatch) / 6.0);
        float cornerR = r == 0 ? 16 : r >= 12 ? 4 + st.radius * 36 : 8;
        Measured shape = Box(size, cornerR).measured(i.local);

        colour fill = colour(0.17, 0.20, 0.26);
        if (r == 0) fill = colour(0.13, 0.15, 0.20);
        else if (r == 1 || r == 7 || r == 8) fill = colour(0.16, 0.19, 0.25);
        else if (r == 3) fill = colour(0.14, 0.16, 0.22);
        else if (r == 4) fill = colour(0.19, 0.23, 0.32);
        else if (r == 5) fill = accent.tinted(colour(0.12, 0.14, 0.18), 0.35);
        else if (r == 6) fill = colour(0.24, 0.27, 0.35);
        else if (r == 9) fill = st.compact != 0 ? accent.tinted(colour(0.15, 0.18, 0.24), 0.3) : colour(0.20, 0.24, 0.31);
        else if (r == 10) fill = st.outline != 0 ? accent.tinted(colour(0.15, 0.18, 0.24), 0.3) : colour(0.20, 0.24, 0.31);
        else if (r == 11) fill = colour(0.14, 0.16, 0.22);
        else if (r >= 12) fill = colours.oklch(0.66, 0.18, float(r - 12) / 6.0);

        if (hov)
            fill = fill.brightened(1.22);

        colour c = colours.transparent;
        c.paint(shape.filled(aa), fill);

        bool selected = r >= 12 && (r - 12) == st.pickedSwatch;
        if (hov || selected || st.outline != 0 || r == 0)
        {
            colour rim = selected ? colours.white : hov ? colour(1.0, 0.85, 0.38) : fill.brightened(1.35);
            c.paint(shape.outlined(selected || hov ? 2.5 : 1.2, aa), rim);
        }

        if (r == 11)
        {
            float trackW = size.x - 24;
            float rad = 6;
            c.paint(Box(float2(trackW, rad * 2), rad).moved(float2(0, 8)).filled(i.local, aa), colour(0.24, 0.28, 0.36));
            float fillW = max(trackW * st.radius, rad * 2);
            c.paint(Box(float2(fillW, rad * 2), rad).moved(float2((fillW - trackW) * 0.5, 8)).filled(i.local, aa), accent);
            float knobX = lerp(-trackW * 0.5 + rad, trackW * 0.5 - rad, st.radius);
            c.paint(Circle(9).moved(float2(knobX, 8)).filled(i.local, aa), colours.white);
            c.paint(Label(text("ROUNDNESS").sans(), 11).moved(float2(0, -10)).filled(i.local, aa), colours.white.withAlpha(0.8));
        }
        else if (r == 4)
            c.paint(Label(text("TREE HIT TESTING").sans(), 16).filled(i.local, aa), colours.white);
        else if (r == 5)
            c.paint(Label(text("NEXT").sans(), 14).filled(i.local, aa), colours.white);
        else if (r == 6)
            c.paint(Label(text("RESET").sans(), 14).filled(i.local, aa), colours.white);
        else if (r == 9)
            c.paint(Label((st.compact != 0 ? text("COMPACT: ON") : text("COMPACT: OFF")).sans(), 13).filled(i.local, aa), colours.white);
        else if (r == 10)
            c.paint(Label((st.outline != 0 ? text("BORDERS: ON") : text("BORDERS: OFF")).sans(), 13).filled(i.local, aa), colours.white);
        else if (r == 3)
            c.paint(Label(text("PICKED SWATCH ").appended(st.pickedSwatch + 1).sans(), 14).filled(i.local, aa), accent.brightened(1.3));
        merge c into frame;
    }
}
