// Step 6: A GPU layout tree (ui.layout).
// Instead of placing rects by hand, declare rows as columns (LayoutRows), prep them, and call layOutRows().
// Here a middle row breathes in height and the stack automatically reflows its neighbours around it.
import xanadu;
import ui;
import ui.layout;

const uint Nodes = 5;
const uint ParentLevels = 1;

[Default(1)] uniform float breathe;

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
list LevelParent levelParents[2];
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

system setup once
{
    LayoutRows rows = treeRows();
    for (uint r = 0; r < Nodes; r++)
        clearRow(rows, r);

    positions[0] = float2(480, 270);
    containers[0] = Container.stack(0, AlignCenter, AlignStretch, 20, 14);
    boxes[0] = centred(float2(460, 100));

    float pulse = breathe > 0 ? 72 + 34 * sin(time * 2.2) : 72;
    boxes[1] = centred(float2(420, 52));
    boxes[2] = centred(float2(420, 68));
    boxes[3] = centred(float2(420, pulse));
    boxes[4] = centred(float2(420, 56));
    for (uint r = 1; r < Nodes; r++)
        containers[r] = (Container)0;

    for (uint k = 0; k < 4; k++)
        childOrder[k] = k + 1;

    LevelParent root;
    root.range = uint4(0, 0, 0, 4);
    root.container = packContainer(containers[0]);
    levelParents[0] = root;

    LevelParent top = (LevelParent)0;
    levelParents[1] = top;

    levelStarts[0] = 0;
    levelStarts[1] = 1;
    levelStarts[2] = 2;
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
    float2 size = laidBoxes[copy].size();
    float aa = 1.0 / max(view[0].scale, 1e-3);
    Measured shape = Box(size, copy == 0 ? 18 : 10).measured(i.local);

    colour fill = copy == 0 ? colour(0.14, 0.16, 0.21)
                : copy == 1 ? colour(0.20, 0.24, 0.34)
                : copy == 2 ? colour(0.22, 0.42, 0.62)
                : copy == 3 ? colour(0.82, 0.56, 0.20)
                            : colour(0.24, 0.52, 0.42);
    colour rim = copy == 0 ? colour(0.28, 0.32, 0.44) : fill.brightened(1.4);

    colour c = colours.transparent;
    c.paint(shape.filled(aa), fill);
    c.paint(shape.outlined(copy == 0 ? 2 : 1.5, aa), rim);

    if (copy == 1)
        c.paint(Label(text("AUTO-SIZED STACK").sans(), 18).filled(i.local, aa), colours.white);
    else if (copy == 2)
        c.paint(Label(text("HEADER CARD").sans(), 16).filled(i.local, aa), colours.white.withAlpha(0.9));
    else if (copy == 3)
        c.paint(Label(text("BREATHING ROW").sans(), 16).filled(i.local, aa), colour(0.08, 0.07, 0.04));
    else if (copy == 4)
        c.paint(Label(text("PUSHED DOWN").sans(), 16).filled(i.local, aa), colours.white.withAlpha(0.9));
    return c;
}
