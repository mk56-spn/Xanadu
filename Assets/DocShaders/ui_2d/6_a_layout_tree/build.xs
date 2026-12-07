// Step 6: A GPU layout tree (ui.layout).
// Instead of placing rects by hand, declare the rows as one block (LayoutRows), say each row's parent, shape() the
// tree, then prep every row and lay them out.
// Here a middle row breathes in height and the stack automatically reflows its neighbours around it.
import xanadu;
import ui;
import ui.layout;

const uint Nodes = 5;
const uint ParentLevels = 1;

[Default(1)] uniform float breathe;

block LayoutRows tree[Nodes, ParentLevels];

[Screen(960, 540)] inbox Screen view;

system setup once
{
    for (uint r = 0; r < Nodes; r++)
        tree.clear(r);

    tree.positions[0] = float2(480, 270);
    tree.containers[0] = Container.stack(0, AlignCenter, AlignStretch, 20, 14);
    tree.boxes[0] = centred(float2(460, 100));

    float pulse = breathe > 0 ? 72 + 34 * sin(time * 2.2) : 72;
    tree.boxes[1] = centred(float2(420, 52));
    tree.boxes[2] = centred(float2(420, 68));
    tree.boxes[3] = centred(float2(420, pulse));
    tree.boxes[4] = centred(float2(420, 56));
    for (uint r = 1; r < Nodes; r++)
        tree.parents[r] = 0;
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
    float2 size = tree.laidBoxes[copy].size();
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
