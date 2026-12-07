// Step 7: Nested rows, columns, grids and flex.
// Containers can stack horizontally or vertically, lay children in a grid, stretch across, and share spare space by Flex.grow.
import xanadu;
import ui;
import ui.layout;

const uint Nodes = 18;
const uint ParentLevels = 3;

[Default(1)] uniform float flexGrow;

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
    LayoutRows rows = treeRows();
    for (uint r = 0; r < Nodes; r++)
    {
        clearRow(rows, r);
        containers[r] = (Container)0;
    }

    // Row 0: Root panel (820 x 440, vertical, fixed size so Flex.grow has spare room).
    positions[0] = float2(480, 270);
    boxes[0] = centred(float2(820, 440));
    containers[0] = fixedStack(0, AlignStart, AlignStretch, 16, 12);

    // Row 1: Top toolbar (horizontal, fixed height 50). Children: 4 (title, grows), 5 (btn), 6 (btn).
    boxes[1] = centred(float2(788, 50));
    containers[1] = fixedStack(Horizontal, AlignStart, AlignStretch, 8, 8);
    boxes[4] = centred(float2(140, 34));
    flexes[4] = { float2(140, 34), float2(100, 0), float2(0), max(flexGrow, 0), 3 };
    boxes[5] = centred(float2(92, 34));
    boxes[6] = centred(float2(92, 34));

    // Row 2: Middle body (horizontal, grows vertically to fill root). Children: 7 (sidebar), 8 (grid).
    boxes[2] = centred(float2(788, 220));
    containers[2] = fixedStack(Horizontal, AlignStart, AlignStretch, 0, 12);
    flexes[2] = { float2(788, 220), float2(0), float2(0), 1.0, 3 };

    // Row 7: Left sidebar (vertical, fixed width 220). Children: 9, 10, 11.
    boxes[7] = centred(float2(220, 220));
    containers[7] = fixedStack(0, AlignStart, AlignStretch, 12, 10);
    boxes[9] = centred(float2(196, 40));
    boxes[10] = centred(float2(196, 40));
    boxes[11] = centred(float2(196, 52));

    // Row 8: Right 3x2 swatch grid (fits its cells, grows horizontally to fill the rest of the body).
    boxes[8] = centred(float2(400, 220));
    Container grid = Container.grid(3, AlignCenter, 16, 14, 14);
    grid.main = AlignCenter;
    containers[8] = grid;
    flexes[8] = { float2(400, 220), float2(0), float2(0), 1.0, 3 };
    for (uint s = 0; s < 6; s++)
        boxes[12 + s] = centred(float2(146, 114));

    // Row 3: Footer bar.
    boxes[3] = centred(float2(788, 36));

    // Child order runs: [1,2,3] | [4,5,6] | [7,8] | [9,10,11] | [12..17]
    childOrder[0] = 1; childOrder[1] = 2; childOrder[2] = 3;
    childOrder[3] = 4; childOrder[4] = 5; childOrder[5] = 6;
    childOrder[6] = 7; childOrder[7] = 8;
    childOrder[8] = 9; childOrder[9] = 10; childOrder[10] = 11;
    for (uint s = 0; s < 6; s++)
        childOrder[11 + s] = 12 + s;

    // Level 0: row 0 | Level 1: rows 1, 2 | Level 2: rows 7, 8 | Top: row 0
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

system backdrop after layOut once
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

    float2 size = laidBoxes[copy].size();
    float aa = 1.0 / max(view[0].scale, 1e-3);
    Measured shape = Box(size, copy == 0 ? 16 : 10).measured(i.local);

    colour fill = colour(0.18, 0.21, 0.28);
    if (copy == 0) fill = colour(0.13, 0.15, 0.20);
    else if (copy == 1 || copy == 7 || copy == 8) fill = colour(0.16, 0.19, 0.25);
    else if (copy == 3) fill = colour(0.15, 0.17, 0.22);
    else if (copy == 4) fill = colour(0.20, 0.25, 0.35);
    else if (copy == 5 || copy == 6) fill = colour(0.24, 0.30, 0.44);
    else if (copy >= 12) fill = colours.oklch(0.66, 0.17, float(copy - 12) / 6.0);

    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);
    c.paint(shape.outlined(copy == 0 ? 2 : 1.25, aa), fill.brightened(1.4));

    if (copy == 4)
        c.paint(Label(text("FLEX TITLE").sans(), 16).filled(i.local, aa), colours.white);
    else if (copy == 5)
        c.paint(Label(text("RUN").sans(), 14).filled(i.local, aa), colours.white);
    else if (copy == 6)
        c.paint(Label(text("RESET").sans(), 14).filled(i.local, aa), colours.white);
    else if (copy == 9)
        c.paint(Label(text("COLUMN ITEM A").sans(), 13).filled(i.local, aa), colours.white.withAlpha(0.85));
    else if (copy == 10)
        c.paint(Label(text("COLUMN ITEM B").sans(), 13).filled(i.local, aa), colours.white.withAlpha(0.85));
    else if (copy == 11)
        c.paint(Label(text("SIDEBAR SLIDER").sans(), 13).filled(i.local, aa), colours.white.withAlpha(0.85));
    else if (copy == 3)
        c.paint(Label(text("3x2 GRID IN FLEX").sans(), 14).filled(i.local, aa), colours.white.withAlpha(0.7));
    return c;
}
