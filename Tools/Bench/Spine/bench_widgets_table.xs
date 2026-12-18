module bench_widgets_table;
use engine.input;
use engine.font.decode;
use ui.ui2d;
use ui.ui2d_click;
use ui.ui2d_draw;
use ui.ui2d_table;
use engine.rich.rich;
use engine.rich.layout;
use engine.rich.draw;

// The bench's probe for ui2d's virtualised table (Tools/Bench/Spine/widgets_table.json): it spawns benchRows TableRow
// entities and a TableRoot, sorted by Score descending and scrolled to the middle. With benchResort 1 it bumps the
// revision every frame, so every measured frame runs the 100,000-row GPU gather, bitonic sort and window bind.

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
        add TableRoot(at: float2(560.0, 196.0), size: float2(700.0, 584.0), rowHeight: 32.0, headerHeight: 40.0,
            widths: float4(250.0, 160.0, 150.0, 140.0), rowCount: 0u, source: 0u, sortCol: 1u, sortAsc: 0u,
            revision: 0u, scroll: 0.0) to root;
        s[1] = 1u;
        rootE[0] = root;
    }
    uint end = min(want, s[0] + 8192u);
    for (uint i = s[0]; i < end; i++) {
        let e = spawn;
        uint h1 = benchHash(i, 11u);
        uint h2 = benchHash(i, 23u);
        uint h3 = benchHash(i, 37u);
        add TableRow(id: i, x: 50.0 + float(h1 % 10000u) / 100.0, y: 1.0 + float(h2 % 4000u) / 100.0,
            z: float(h3 % 60000u) / 100.0) to e;
    }
    s[0] = end;
    Entity te = rootE[0];
    if (end >= want && s[2] != want + 1u) {
        s[2] = want + 1u;
        s[3] += 1u;
        if (has<TableRoot>(te)) {
            at<TableRoot>(te)->rowCount = want;
            at<TableRoot>(te)->revision = s[3];
            at<TableRoot>(te)->scroll = 24976.0 * 32.0;
        }
    } else if (end >= want && benchResort != 0u && want > 0u) {
        s[3] += 1u;
        if (has<TableRoot>(te)) at<TableRoot>(te)->revision = s[3];
    }
}
