module bench_widgets_table;
use engine.input;
use engine.font.decode;
use ui.ui2d;
use ui.ui2d_click;
use ui.ui2d_draw;
use ui.ui2d_table;
use engine.text;

// The bench's probe for ui2d's virtualised table (Tools/Bench/Spine/widgets_table.json): it writes benchRows rows of
// four typed columns into tableWords and a TableRoot, sorted by Score descending and scrolled to the middle. With
// benchResort 1 it bumps the revision every frame, so every measured frame runs the 100,000-row GPU key gather, radix
// sort and window bind.

[Default(100000)] uniform uint benchRows;
[Default(1)] uniform uint benchResort;

uint benchHash(uint a, uint b)
{
    uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u;
    h ^= h >> 15u; h *= 0x2C1B3C6Du; h ^= h >> 12u; h *= 0x297A2D39u; h ^= h >> 15u;
    return h;
}

system bench_table
    once
{
    list uint s[4];   // rows made, root made, rowCount applied + 1, revision
    list Entity rootE[1];

    uint want = min(benchRows, TableMaxRows);
    if (s[1] == 0u) {
        let root = spawn;
        add UiNode(box: uiCentred(float2(700.0, 584.0)), position: float2(910.0, 488.0), turn: 0.0, opacity: 1.0, owner: 0u, paintRank: 1u, flags: UiFlagClips) to root;
        add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
            padding: 0.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to root;
        add UiFill(colour: float4(0.09, 0.10, 0.14, 1.0), radius: 12.0) to root;
        add DrawOrder(1u) to root;
        add TableRoot(cols: 4u, stride: 4u, rowCount: 0u, rowHeight: 32.0, em: 18.0, sortCol: 1u, sortAsc: 0u, order: 1u) to root;
        for (uint c = 0u; c < 4u; c++) {
            TableColumn col;
            col.name0 = uint4(c == 0u ? 0x656D614Eu : c == 1u ? 0x726F6353u : c == 2u ? 0x657A6953u : 0x656D6954u, c == 1u ? 0x65u : 0u, 0u, 0u);
            col.name1 = uint4(0u, 0u, 0u, 0u);
            col.kind = c == 0u ? TableUint : TableFloat;
            col.lanes = 1u; col.word = c; col.width = c == 0u ? 250.0 : 150.0;
            tableColumns[c] = col;
        }
        s[1] = 1u;
        rootE[0] = root;
    }
    uint end = min(want, s[0] + 8192u);
    for (uint i = s[0]; i < end; i++) {
        tableWords[i * 4u] = i;
        tableWords[i * 4u + 1u] = asuint(50.0 + float(benchHash(i, 11u) % 10000u) / 100.0);
        tableWords[i * 4u + 2u] = asuint(1.0 + float(benchHash(i, 23u) % 4000u) / 100.0);
        tableWords[i * 4u + 3u] = asuint(float(benchHash(i, 37u) % 60000u) / 100.0);
    }
    s[0] = end;
    Entity te = rootE[0];
    if (end >= want && s[2] != want + 1u) {
        s[2] = want + 1u;
        s[3] += 1u;
        ui2dTableScrollTo(24976u);
        if (has<TableRoot>(te)) {
            at<TableRoot>(te)->rowCount = want;
            at<TableRoot>(te)->revision = s[3];
        }
    } else if (end >= want && benchResort != 0u && want > 0u) {
        s[3] += 1u;
        if (has<TableRoot>(te)) at<TableRoot>(te)->revision = s[3];
    }
}
