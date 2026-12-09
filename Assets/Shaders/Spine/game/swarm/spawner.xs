module game.swarm.spawner;
use game.swarm.swarm;
use game.swarm.foes;

// ── The spawner ─────────────────────────────────────────────────────────────────────────────────────────────────────

/// One thread: the foes owed this frame, each from a place just off an edge. Runners join after 15 s and brutes after
/// 40; all grow tougher the longer the run goes.
system swarm_spawn
    after swarm_foes
    once
{
    if (swarm_start.state[7] != 0u) return;
    float t = swarm_start.clock[0];
    swarm_start.clock[1] += dt * min(spawnRate + spawnGrowth * t, 45.0);
    uint owed = min(uint(swarm_start.clock[1]), 32u);
    swarm_start.clock[1] -= float(owed);
    if (swarm_start.state[11] + owed > SwarmMostFoes) owed = SwarmMostFoes - min(swarm_start.state[11], SwarmMostFoes);
    float tough = 1.0 + t / 75.0;

    for (uint k = 0u; k < owed; k++) {
        uint key = swarm_start.state[12]++;
        float along = swarmRoll(key, 1u);
        uint side = uint(swarmRoll(key, 2u) * 4.0);
        float2 at = side == 0u ? float2(along * SwarmWidth, -40.0)
            : side == 1u ? float2(SwarmWidth + 40.0, along * SwarmHeight)
            : side == 2u ? float2(along * SwarmWidth, SwarmHeight + 40.0)
            : float2(-40.0, along * SwarmHeight);
        float roll = swarmRoll(key, 3u);

        let f = spawn;
        add SwarmFoe to f;
        add Motion(at: at, vel: float2(0.0, 0.0)) to f;
        add Bucket(SwarmNoSlot) to f;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to f;
        add Target(FinalFrame) to f;
        add DrawOrder(2u) to f;
        if (t > 40.0 && roll < 0.07) {
            add Brute to f;
            add Radius(34.0) to f;
            add Health(hp: 240.0 * tough, most: 240.0 * tough, hurt: 9.0) to f;
            add Stats(speed: 75.0, bite: 45.0, worth: 8.0) to f;
            add Tint(float4(0.72, 0.38, 1.0, 1.0)) to f;
        } else if (t > 15.0 && roll < 0.32) {
            add Runner to f;
            add Radius(11.0) to f;
            add Health(hp: 14.0 * tough, most: 14.0 * tough, hurt: 9.0) to f;
            add Stats(speed: 270.0, bite: 12.0, worth: 2.0) to f;
            add Tint(float4(1.0, 0.84, 0.2, 1.0)) to f;
        } else {
            add Grunt to f;
            add Radius(16.0) to f;
            add Health(hp: 30.0 * tough, most: 30.0 * tough, hurt: 9.0) to f;
            add Stats(speed: 135.0 + 25.0 * swarmRoll(key, 4u), bite: 20.0, worth: 1.0) to f;
            add Tint(float4(1.0, 0.36, 0.26, 1.0)) to f;
        }
    }
}
