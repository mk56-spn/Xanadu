module bench_collide;
use engine.collide;

// The bench's collision probe (Tools/Bench/Spine/collide.json): benchColliders circles of radius 1 on a grid 512
// across. benchDense 0 spaces them 5 apart (no contacts: the broad phase alone); 1 spaces them 1.9 apart, so each
// touches its neighbours left, right, above and below (about two contacts a circle). With benchMove 1 the grid
// drifts each frame so the grid, narrow phase and contact sort rerun every frame; with 0 it holds still, the
// fingerprint stays put and they are skipped. The sweep changes only uniforms, so the probe spawns (in batches) and
// despawns circles to match benchColliders and places every circle each frame.

[Default(10000)] uniform uint benchColliders;
[Default(1)] uniform uint benchMove;
[Default(0)] uniform uint benchDense;

component BenchSlot {
    uint i;
}

system bench_spawn
    once
{
    list uint made[1];
    uint want = min(benchColliders, CollisionMaxColliders);
    made[0] = min(made[0], want);
    uint end = min(want, made[0] + 8192u);
    for (uint i = made[0]; i < end; i++) {
        let e = spawn;
        add BenchSlot(i: i) to e;
        add Position(at: float3(0.0)) to e;
        add Circle(radius: 1.0) to e;
    }
    made[0] = end;
}

system bench_place
    each entity e (in BenchSlot s, inout Position p)
{
    if (s.i >= benchColliders) {
        despawn e;
        return;
    }
    float spacing = benchDense != 0u ? 1.9 : 5.0;
    float drift = benchMove != 0u ? float(frameIndex % 1024u) * 0.25 : 0.0;
    p.at = float3(float(s.i % 512u) * spacing + drift, float(s.i / 512u) * spacing, 0.0);
}
