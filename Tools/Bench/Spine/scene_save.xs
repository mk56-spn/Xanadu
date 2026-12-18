module scene_save;

// The bench's 100,000-entity save probe (Tools/Bench/Spine/scene_save.json): seeds the scene in frame 0, then the
// bench host saves it to Assets-like "bench/scene" in memory, chunk by chunk across frames.

scene Bench = "bench/scene";
indexed component SceneId { uint scene; }
[Saved] component Small { uint v; }

system bench_seed
    once
{
    list uint seeded[1];
    uint start = seeded[0];
    if (start >= 100000u) return;
    uint end = min(start + 10000u, 100000u);
    for (uint i = start; i < end; i++) {
        let e = spawn;
        add SceneId(scene: 1u) to e;
        add Small(v: i % 1000u) to e;
    }
    seeded[0] = end;
}
