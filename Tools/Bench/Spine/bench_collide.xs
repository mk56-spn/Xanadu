module bench_collide;
use engine.collide;

// The bench's collision probe (Tools/Bench/Spine/collide.json): benchColliders circles of radius 1 spread on a
// spacing-5 grid; with benchMove 1 every circle drifts each frame so the grid rebuilds every frame, with 0 the
// fingerprint stays put and the rebuild is skipped. Entities are spawned in batches across warmup frames.

[Default(10000)] uniform uint benchColliders;
[Default(1)] uniform uint benchMove;

system bench_spawn
    once
{
    list uint made[1];
    uint want = min(benchColliders, CollisionMaxColliders);
    uint end = min(want, made[0] + 8192u);
    for (uint i = made[0]; i < end; i++) {
        float x = float(i % 512u) * 5.0;
        float y = float(i / 512u) * 5.0;
        let e = spawn;
        add Position(at: float3(x, y, 0.0)) to e;
        add Circle(radius: 1.0) to e;
    }
    made[0] = max(made[0], end);
}

system bench_move
    each entity e (inout Position p)
{
    if (benchMove != 0u) p.at.x += dt * 120.0;
}
