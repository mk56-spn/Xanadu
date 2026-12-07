// Step 8: Hit-testing a laid-out tree.
// rowHolds(rows, r, s.at) tests pointer hits through each row's laid box, transforms, and ancestor clips;
// pointedAt(worlds[r].world(), s.at, box.size()) turns the pointer into the row's own local pixels.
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
list LevelParent levelParents[6];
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
        st.pickedSwatch = 2;
        st.outline = 1;
        st.radius = 0.45;
        state = st;
    }

    LayoutRows rows = treeRows();
    for (uint r = 0; r < Nodes; r++)
    {
        clearRow(rows, r);
        containers[r] = (Container)0;
    }

    float pad = st.compact != 0 ? 8 : 18;
    float gap = st.compact != 0 ? 6 : 12;

    positions[0] = float2(480, 270);
    boxes[0] = centred(float2(820, 440));
    containers[0] = fixedStack(0, AlignStart, AlignStretch, pad, gap);

    boxes[1] = centred(float2(788, 50));
    containers[1] = fixedStack(Horizontal, AlignStart, AlignStretch, 8, 8);
    boxes[4] = centred(float2(140, 34));
    flexes[4] = { float2(140, 34), float2(100, 0), float2(0), 1.0, 3 };
    boxes[5] = centred(float2(96, 34));
    boxes[6] = centred(float2(96, 34));
    takesInput[5] = 1;
    takesInput[6] = 1;

    boxes[2] = centred(float2(788, 220));
    containers[2] = fixedStack(Horizontal, AlignStart, AlignStretch, 0, gap);
    flexes[2] = { float2(788, 220), float2(0), float2(0), 1.0, 3 };

    boxes[7] = centred(float2(226, 220));
    containers[7] = fixedStack(0, AlignStart, AlignStretch, 12, gap);
    boxes[9] = centred(float2(202, 42));
    boxes[10] = centred(float2(202, 42));
    boxes[11] = centred(float2(202, 46));
    takesInput[9] = 1;
    takesInput[10] = 1;
    takesInput[11] = 1;

    boxes[8] = centred(float2(400, 220));
    Container grid = Container.grid(3, AlignCenter, pad, gap, gap);
    grid.main = AlignCenter;
    containers[8] = grid;
    flexes[8] = { float2(400, 220), float2(0), float2(0), 1.0, 3 };
    for (uint s = 0; s < 6; s++)
    {
        boxes[12 + s] = centred(float2(144, 112));
        takesInput[12 + s] = 1;
    }

    boxes[3] = centred(float2(788, 36));

    childOrder[0] = 1; childOrder[1] = 2; childOrder[2] = 3;
    childOrder[3] = 4; childOrder[4] = 5; childOrder[5] = 6;
    childOrder[6] = 7; childOrder[7] = 8;
    childOrder[8] = 9; childOrder[9] = 10; childOrder[10] = 11;
    for (uint s = 0; s < 6; s++)
        childOrder[11 + s] = 12 + s;

    levelParents[0] = makeParent(0, 0, 3, containers[0]);
    levelParents[1] = makeParent(1, 3, 3, containers[1]);
    levelParents[2] = makeParent(2, 6, 2, containers[2]);
    levelParents[3] = makeParent(7, 8, 3, containers[7]);
    levelParents[4] = makeParent(8, 11, 6, containers[8]);
    LevelParent top = (LevelParent)0;
    levelParents[5] = top;

    levelStarts[0] = 0;
    levelStarts[1] = 1;
    levelStarts[2] = 3;
    levelStarts[3] = 5;
    levelStarts[4] = 6;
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

    if (s.pressed && hit == 11)
        st.dragging = 1;
    if (st.dragging != 0)
    {
        Rectangle sliderBox = laidBoxes[11];
        float2 lp = pointedAt(worlds[11].world(), s.at, sliderBox.size()).local;
        st.radius = saturate((lp.x - sliderBox.min.x) / max(sliderBox.size().x, 1.0));
        if (!s.held)
            st.dragging = 0;
    }

    if (s.released && hit != 0 && rowHolds(rows, hit, s.pressedAt))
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
    if (copy == 2)
        return colours.transparent;

    State st = state;
    float2 size = laidBoxes[copy].size();
    float aa = 1.0 / max(view[0].scale, 1e-3);
    bool hov = takesInput[copy] != 0 && st.hovered == copy;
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
