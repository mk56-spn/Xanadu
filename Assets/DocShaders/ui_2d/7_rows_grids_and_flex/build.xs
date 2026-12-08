// Step 7: Nested rows, columns, grids and flex.
// Containers can stack horizontally or vertically, lay children in a grid, stretch across, and share spare space by Flex.grow.
import xanadu;
import ui;
import ui.layout;

const uint Nodes = 18;
const uint ParentLevels = 3;

[Default(1)] uniform float flexGrow;

block LayoutRows tree[Nodes, ParentLevels];

[Screen(960, 540)] inbox Screen view;

system setup once
{
    for (uint r = 0; r < Nodes; r++)
        tree.clear(r);

    // Row 0: Root panel (820 x 440, vertical, fixed size so Flex.grow has spare room).
    tree.positions[0] = float2(480, 270);
    tree.size(0, float2(820, 440));
    tree.containers[0] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 16, 12);

    // Row 1: Top toolbar (horizontal, fixed height 50). Children: 4 (title, grows), 5 (btn), 6 (btn).
    tree.size(1, float2(788, 50));
    tree.containers[1] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 8, 8);
    tree.flex(4, float2(140, 34), max(flexGrow, 0), float2(100, 0));
    tree.size(5, float2(92, 34));
    tree.size(6, float2(92, 34));

    // Row 2: Middle body (horizontal, grows vertically to fill root). Children: 7 (sidebar), 8 (grid).
    tree.flex(2, float2(788, 220));
    tree.containers[2] = Container.fixedStack(Horizontal, AlignStart, AlignStretch, 0, 12);

    // Row 7: Left sidebar (vertical, fixed width 220). Children: 9, 10, 11.
    tree.size(7, float2(220, 220));
    tree.containers[7] = Container.fixedStack(Vertical, AlignStart, AlignStretch, 12, 10);
    tree.size(9, float2(196, 40));
    tree.size(10, float2(196, 40));
    tree.size(11, float2(196, 52));

    // Row 8: Right 3x2 swatch grid (fits its cells, grows horizontally to fill the rest of the body).
    tree.flex(8, float2(400, 220));
    tree.containers[8] = Container.grid(3, AlignCenter, 16, 14, 14, AlignCenter);
    for (uint s = 0; s < 6; s++)
        tree.size(12 + s, float2(146, 114));

    // Row 3: Footer bar.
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
        if (r == 2)
            merge colours.transparent into frame;

        float2 size = tree.laidBoxes[r].size();
        float aa = view.aa;
        Measured shape = Box(size, r == 0 ? 16 : 10).measured(i.local);

        colour fill = colour(0.18, 0.21, 0.28);
        if (r == 0) fill = colour(0.13, 0.15, 0.20);
        else if (r == 1 || r == 7 || r == 8) fill = colour(0.16, 0.19, 0.25);
        else if (r == 3) fill = colour(0.15, 0.17, 0.22);
        else if (r == 4) fill = colour(0.20, 0.25, 0.35);
        else if (r == 5 || r == 6) fill = colour(0.24, 0.30, 0.44);
        else if (r >= 12) fill = colours.oklch(0.66, 0.17, float(r - 12) / 6.0);

        colour c = colours.transparent;
        c.paint(shape.filled(aa), fill);
        c.paint(shape.outlined(r == 0 ? 2 : 1.25, aa), fill.brightened(1.4));

        if (r == 4)
            c.paint(Label(text("FLEX TITLE").sans(), 16).filled(i.local, aa), colours.white);
        else if (r == 5)
            c.paint(Label(text("RUN").sans(), 14).filled(i.local, aa), colours.white);
        else if (r == 6)
            c.paint(Label(text("RESET").sans(), 14).filled(i.local, aa), colours.white);
        else if (r == 9)
            c.paint(Label(text("COLUMN ITEM A").sans(), 13).filled(i.local, aa), colours.white.withAlpha(0.85));
        else if (r == 10)
            c.paint(Label(text("COLUMN ITEM B").sans(), 13).filled(i.local, aa), colours.white.withAlpha(0.85));
        else if (r == 11)
            c.paint(Label(text("SIDEBAR SLIDER").sans(), 13).filled(i.local, aa), colours.white.withAlpha(0.85));
        else if (r == 3)
            c.paint(Label(text("3x2 GRID IN FLEX").sans(), 14).filled(i.local, aa), colours.white.withAlpha(0.7));
        merge c into frame;
    }
}
