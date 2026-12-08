// Step 6: A GPU layout tree (ui.layout).
// Instead of placing rects by hand, declare the rows as one block (LayoutRows), say each row's parent, shape() the
// tree, then call tree.run() to pack inputs and lay out every row.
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
    tree.containers[0] = Container.stack(Vertical, AlignCenter, AlignStretch, 20, 14);
    tree.size(0, float2(460, 100));

    float pulse = breathe > 0 ? 72 + 34 * sin(time * 2.2) : 72;
    tree.size(1, float2(420, 52));
    tree.size(2, float2(420, 68));
    tree.size(3, float2(420, pulse));
    tree.size(4, float2(420, 56));
    for (uint r = 1; r < Nodes; r++)
        tree.parents[r] = 0;
    tree.shape();
}

tree.run() after setup;

system backdrop after tree_run once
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
        float2 size = tree.laidBoxes[r].size();
        float aa = view.aa;
        Measured shape = Box(size, r == 0 ? 18 : 10).measured(i.local);

        colour fill = r == 0 ? colour(0.14, 0.16, 0.21)
                    : r == 1 ? colour(0.20, 0.24, 0.34)
                    : r == 2 ? colour(0.22, 0.42, 0.62)
                    : r == 3 ? colour(0.82, 0.56, 0.20)
                             : colour(0.24, 0.52, 0.42);
        colour rim = r == 0 ? colour(0.28, 0.32, 0.44) : fill.brightened(1.4);

        colour c = colours.transparent;
        c.paint(shape.filled(aa), fill);
        c.paint(shape.outlined(r == 0 ? 2 : 1.5, aa), rim);

        if (r == 1)
            c.paint(Label(text("AUTO-SIZED STACK").sans(), 18).filled(i.local, aa), colours.white);
        else if (r == 2)
            c.paint(Label(text("HEADER CARD").sans(), 16).filled(i.local, aa), colours.white.withAlpha(0.9));
        else if (r == 3)
            c.paint(Label(text("BREATHING ROW").sans(), 16).filled(i.local, aa), colour(0.08, 0.07, 0.04));
        else if (r == 4)
            c.paint(Label(text("PUSHED DOWN").sans(), 16).filled(i.local, aa), colours.white.withAlpha(0.9));
        merge c into frame;
    }
}
