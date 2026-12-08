module bench_world;
use ui2d;
use ui2d_draw;

// The bench's probe world (Tools/Bench/Spine/*.json): benchNodes filled boxes, laid out by ui2d in rows of
// BenchPerRow under one column and drawn by ui2d_draw. It grows to benchNodes and never shrinks: sweep it upwards.

public const uint BenchPerRow = 40u;
[Default(1000)] uniform uint benchNodes;

system bench_spawn
    once
{
    list uint made[4];   // fills made, root id + 1, current row id, rows made
    uint want = min(benchNodes, 30000u);
    if (made[1] == 0u) {
        let root = spawn;
        add UiNode(box: float4(-940.0, -530.0, 940.0, 530.0), position: float2(960.0, 540.0), turn: 0.0, opacity: 1.0,
            parentId: UiNoParent, owner: 0u, rank: 0u, flags: UiFlagIsContainer) to root;
        add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStart, columns: 0u,
            padding: 4.0, spacing: 1.0, rowSpacing: 0.0, skew: 0.0) to root;
        add UiFill(colour: float4(0.05, 0.05, 0.07, 1.0), radius: 0.0) to root;
        add DrawOrder(1u) to root;
        made[1] = root.id + 1u;
    }
    for (uint n = made[0]; n < want; n++) {
        if (n % BenchPerRow == 0u) {
            let row = spawn;
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                parentId: made[1] - 1u, owner: 0u, rank: made[3], flags: UiFlagIsContainer | UiFlagFits) to row;
            add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoWidth | UiAutoHeight, main: UiAlignStart,
                cross: UiAlignCenter, columns: 0u, padding: 0.0, spacing: 1.0, rowSpacing: 0.0, skew: 0.0) to row;
            made[2] = row.id;
            made[3] += 1u;
        }
        let e = spawn;
        add UiNode(box: float4(-20.0, -1.0, 20.0, 1.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
            parentId: made[2], owner: 0u, rank: n % BenchPerRow, flags: 0u) to e;
        add UiFill(colour: float4(float(n % 7u) / 7.0, 0.5, 0.8, 1.0), radius: 0.0) to e;
        add DrawOrder(2u) to e;
    }
    made[0] = max(made[0], want);
}
