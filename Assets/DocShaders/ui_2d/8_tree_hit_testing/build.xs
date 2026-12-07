// Step 8: Hit-testing a laid-out tree.
// tree.holds(r, s.at) tests pointer hits through each row's laid box, transforms, and ancestor clips;
// tree.along(r, s.at) turns the pointer into a 0..1 place across the row's laid box (tree.local gives its own pixels).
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
    tree.boxes[0] = centred(float2(820, 440));
    tree.containers[0] = Container.fixedStack(0, AlignStart, AlignStretch, pad, gap);

    tree.boxes[1] = centred(float2(788, 50));
    tree.containers[1] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 8, 8);
    tree.boxes[4] = centred(float2(140, 34));
    tree.flexes[4] = Flex.grows(float2(140, 34), 1.0, float2(100, 0));
    tree.boxes[5] = centred(float2(96, 34));
    tree.boxes[6] = centred(float2(96, 34));
    tree.takesInput[5] = 1;
    tree.takesInput[6] = 1;

    tree.boxes[2] = centred(float2(788, 220));
    tree.containers[2] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 0, gap);
    tree.flexes[2] = Flex.grows(float2(788, 220));

    tree.boxes[7] = centred(float2(226, 220));
    tree.containers[7] = Container.fixedStack(0, AlignStart, AlignStretch, 12, gap);
    tree.boxes[9] = centred(float2(202, 42));
    tree.boxes[10] = centred(float2(202, 42));
    tree.boxes[11] = centred(float2(202, 46));
    tree.takesInput[9] = 1;
    tree.takesInput[10] = 1;
    tree.takesInput[11] = 1;

    tree.boxes[8] = centred(float2(400, 220));
    Container grid = Container.grid(3, AlignCenter, pad, gap, gap);
    grid.main = AlignCenter;
    tree.containers[8] = grid;
    tree.flexes[8] = Flex.grows(float2(400, 220));
    for (uint s = 0; s < 6; s++)
    {
        tree.boxes[12 + s] = centred(float2(144, 112));
        tree.takesInput[12 + s] = 1;
    }

    tree.boxes[3] = centred(float2(788, 36));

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

    if (s.pressed && hit == 11)
        st.dragging = 1;
    if (st.dragging != 0)
    {
        st.radius = tree.along(11, s.at);
        if (!s.held)
            st.dragging = 0;
    }

    if (s.released && hit != 0 && tree.holds(hit, s.pressedAt))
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
    if (copy == 2)
        return colours.transparent;

    State st = state;
    float2 size = tree.laidBoxes[copy].size();
    float aa = 1.0 / max(view[0].scale, 1e-3);
    bool hov = tree.takesInput[copy] != 0 && st.hovered == copy;
    colour accent = colours.oklch(0.74, 0.18, float(st.pickedSwatch) / 6.0);
    float cornerR = copy == 0 ? 16 : copy >= 12 ? 4 + st.radius * 36 : 8;
    Measured shape = Box(size, cornerR).measured(i.local);

    colour fill = colour(0.17, 0.20, 0.26);
    if (copy == 0) fill = colour(0.13, 0.15, 0.20);
    else if (copy == 1 || copy == 7 || copy == 8) fill = colour(0.16, 0.19, 0.25);
    else if (copy == 3) fill = colour(0.14, 0.16, 0.22);
    else if (copy == 4) fill = colour(0.19, 0.23, 0.32);
    else if (copy == 5) fill = accent.tinted(colour(0.12, 0.14, 0.18), 0.35);
    else if (copy == 6) fill = colour(0.24, 0.27, 0.35);
    else if (copy == 9) fill = st.compact != 0 ? accent.tinted(colour(0.15, 0.18, 0.24), 0.3) : colour(0.20, 0.24, 0.31);
    else if (copy == 10) fill = st.outline != 0 ? accent.tinted(colour(0.15, 0.18, 0.24), 0.3) : colour(0.20, 0.24, 0.31);
    else if (copy == 11) fill = colour(0.14, 0.16, 0.22);
    else if (copy >= 12) fill = colours.oklch(0.66, 0.18, float(copy - 12) / 6.0);

    if (hov)
        fill = fill.brightened(1.22);

    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);

    bool selected = copy >= 12 && (copy - 12) == st.pickedSwatch;
    if (hov || selected || st.outline != 0 || copy == 0)
    {
        colour rim = selected ? colours.white : hov ? colour(1.0, 0.85, 0.38) : fill.brightened(1.35);
        c.paint(shape.outlined(selected || hov ? 2.5 : 1.2, aa), rim);
    }

    if (copy == 11)
    {
        float trackW = size.x - 24;
        float r = 6;
        c.paint(Box(float2(trackW, r * 2), r).moved(float2(0, 8)).filled(i.local, aa), colour(0.24, 0.28, 0.36));
        float fillW = max(trackW * st.radius, r * 2);
        c.paint(Box(float2(fillW, r * 2), r).moved(float2((fillW - trackW) * 0.5, 8)).filled(i.local, aa), accent);
        float knobX = lerp(-trackW * 0.5 + r, trackW * 0.5 - r, st.radius);
        c.paint(Circle(9).moved(float2(knobX, 8)).filled(i.local, aa), colours.white);
        c.paint(Label(text("ROUNDNESS").sans(), 11).moved(float2(0, -10)).filled(i.local, aa), colours.white.withAlpha(0.8));
    }
    else if (copy == 4)
        c.paint(Label(text("TREE HIT TESTING").sans(), 16).filled(i.local, aa), colours.white);
    else if (copy == 5)
        c.paint(Label(text("NEXT").sans(), 14).filled(i.local, aa), colours.white);
    else if (copy == 6)
        c.paint(Label(text("RESET").sans(), 14).filled(i.local, aa), colours.white);
    else if (copy == 9)
        c.paint(Label((st.compact != 0 ? text("COMPACT: ON") : text("COMPACT: OFF")).sans(), 13).filled(i.local, aa), colours.white);
    else if (copy == 10)
        c.paint(Label((st.outline != 0 ? text("BORDERS: ON") : text("BORDERS: OFF")).sans(), 13).filled(i.local, aa), colours.white);
    else if (copy == 3)
    {
        Text msg = text("PICKED SWATCH ");
        msg.append(st.pickedSwatch + 1);
        c.paint(Label(msg.sans(), 14).filled(i.local, aa), accent.brightened(1.3));
    }
    return c;
}
