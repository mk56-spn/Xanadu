module game.swarm_field;
use game.swarm;

// SWARM's field (game/swarm.xs has the rest): bolts hitting foes through the grid, foes chasing the ship and keeping
// apart, gems drawn to the ship, sparks, the spawner, and every thing's draw rect.

// ── Bolts ───────────────────────────────────────────────────────────────────────────────────────────────────────────

/// A thread a bolt: it flies until it goes off the field, runs out, or hits the first foe it touches in the cells round
/// it; the hit goes on the foe's grid slot for the foe to take, and throws two sparks.
system swarm_bolts
    after swarm_ship
    each entity e (inout Motion m, inout Life l, in Radius r, in Stats s) with Bolt
{
    l.age += dt;
    m.at += m.vel * dt;
    if (swarm_start.state[7] == 2u || l.age >= l.span || any(m.at < float2(-40.0, -40.0))
        || any(m.at > float2(SwarmWidth, SwarmHeight) + 40.0)) {
        despawn e;
        return;
    }

    uint2 cell = swarmCellAt(m.at);
    for (int dy = -1; dy <= 1; dy++) {
        for (int dx = -1; dx <= 1; dx++) {
            int2 c = int2(cell) + int2(dx, dy);
            if (any(c < int2(0, 0)) || c.x >= int(SwarmColumns) || c.y >= int(SwarmRows)) continue;
            uint at = uint(c.y) * SwarmColumns + uint(c.x);
            uint n = min(swarm_grid_clear.fill[at], SwarmPerCell);
            for (uint k = 0u; k < n; k++) {
                uint i = at * SwarmPerCell + k;
                float4 foe = swarm_grid_fill.foes[i];
                if (distance(foe.xy, m.at) > foe.z + r.r) continue;
                InterlockedAdd(swarm_grid_fill.hits[i], uint(s.bite));
                soundPlay(SoundHit, 0.35, 0.9 + 0.5 * swarmRoll(e.id, 30u));
                float2 back = normalize(m.vel);
                for (uint j = 0u; j < 2u; j++) {
                    float a = atan2(-back.y, -back.x) + (swarmRoll(e.id, 40u + j) - 0.5) * 1.6;
                    let sp = spawn;
                    add Spark to sp;
                    add Motion(at: m.at, vel: float2(cos(a), sin(a)) * (200.0 + 300.0 * swarmRoll(e.id, 50u + j))) to sp;
                    add Radius(3.0) to sp;
                    add Life(age: 0.0, span: 0.25) to sp;
                    add Tint(float4(1.0, 0.95, 0.7, 1.0)) to sp;
                    add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to sp;
                    add Target(FinalFrame) to sp;
                    add DrawOrder(3u) to sp;
                }
                despawn e;
                return;
            }
        }
    }
}

// ── Foes ────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// A thread a foe: it takes this frame's hits (knocked back, flashing), dies into a gem and a burst of sparks, or chases
/// the ship, kept apart from the foes in the cells round it, biting the ship while it touches it.
system swarm_foes
    after swarm_bolts
    each entity e (inout Motion m, inout Health h, in Radius r, in Bucket b, in Stats s, in Tint t) with SwarmFoe
{
    if (swarm_start.state[7] == 2u) {
        despawn e;
        return;
    }
    uint ship = swarm_start.state[1] - 1u;
    Motion hero = get<Motion>(ship);
    float2 toShip = hero.at - m.at;
    float far = max(length(toShip), 1e-3);
    float2 ahead = toShip / far;

    h.hurt += dt;
    if (b.slot != SwarmNoSlot) {
        uint dealt = swarm_grid_fill.hits[b.slot];
        if (dealt > 0u) {
            h.hp -= float(dealt);
            h.hurt = 0.0;
            m.vel -= ahead * (60.0 + 6000.0 / (r.r * r.r));
        }
    }
    if (h.hp <= 0.0) {
        InterlockedAdd(swarm_start.state[4], uint(s.worth) * 10u);
        InterlockedAdd(swarm_start.state[9], 1u);
        soundPlay(SoundSelect, 0.5, clamp(18.0 / r.r, 0.5, 1.8));
        let g = spawn;
        add Gem to g;
        add Motion(at: m.at, vel: float2(0.0, 0.0)) to g;
        add Radius(6.0 + 2.0 * min(s.worth, 6.0)) to g;
        add Life(age: 0.0, span: 25.0) to g;
        add Stats(speed: 0.0, bite: 0.0, worth: s.worth) to g;
        add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to g;
        add Target(FinalFrame) to g;
        add DrawOrder(1u) to g;
        uint sparks = 6u + uint(r.r / 4.0);
        for (uint j = 0u; j < sparks; j++) {
            float a = 6.2831853 * (float(j) + swarmRoll(e.id, 60u + j)) / float(sparks);
            let sp = spawn;
            add Spark to sp;
            add Motion(at: m.at, vel: float2(cos(a), sin(a)) * (150.0 + 10.0 * r.r * swarmRoll(e.id, 90u + j))) to sp;
            add Radius(3.0 + r.r * 0.12) to sp;
            add Life(age: 0.0, span: 0.35 + 0.3 * swarmRoll(e.id, 120u + j)) to sp;
            add Tint(t.colour) to sp;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to sp;
            add Target(FinalFrame) to sp;
            add DrawOrder(3u) to sp;
        }
        despawn e;
        return;
    }

    // Kept apart: pushed off every foe it overlaps in the cells round it.
    float2 apart = float2(0.0, 0.0);
    uint2 cell = swarmCellAt(m.at);
    int reach = r.r > SwarmCellSize * 0.5 ? 2 : 1;
    for (int dy = -reach; dy <= reach; dy++) {
        for (int dx = -reach; dx <= reach; dx++) {
            int2 c = int2(cell) + int2(dx, dy);
            if (any(c < int2(0, 0)) || c.x >= int(SwarmColumns) || c.y >= int(SwarmRows)) continue;
            uint at = uint(c.y) * SwarmColumns + uint(c.x);
            uint n = min(swarm_grid_clear.fill[at], SwarmPerCell);
            for (uint k = 0u; k < n; k++) {
                float4 o = swarm_grid_fill.foes[at * SwarmPerCell + k];
                if (asuint(o.w) == e.id) continue;
                float2 off = m.at - o.xy;
                float d = length(off);
                float touch = r.r + o.z;
                if (d < touch && d > 1e-3) apart += off / d * (touch - d) * (o.z / (r.r + o.z));
            }
        }
    }

    // The chase; and the bite, while touching the ship.
    if (swarm_start.state[7] == 0u) {
        m.vel += (ahead * s.speed - m.vel) * min(1.0, 3.0 * dt);
        float touch = r.r + get<Radius>(ship).r;
        if (far < touch) {
            InterlockedAdd(swarm_start.state[10], uint(s.bite * dt * 100.0));
            apart -= ahead * (touch - far) * 0.5;
        }
    } else {
        m.vel *= exp(-2.0 * dt);
    }
    m.at += m.vel * dt + apart * min(1.0, 12.0 * dt);
}

// ── Gems and sparks ─────────────────────────────────────────────────────────────────────────────────────────────────

/// A thread a gem: drawn to the ship once near (nearer still at higher levels), taken when it reaches it, gone in time.
system swarm_gems
    after swarm_foes
    each entity e (inout Motion m, inout Life l, in Stats s) with Gem
{
    l.age += dt;
    if (swarm_start.state[7] == 2u || l.age >= l.span) {
        despawn e;
        return;
    }
    Motion hero = get<Motion>(swarm_start.state[1] - 1u);
    float2 toShip = hero.at - m.at;
    float far = length(toShip);
    if (swarm_start.state[7] == 0u && far < 26.0) {
        InterlockedAdd(swarm_start.state[5], uint(s.worth));
        InterlockedAdd(swarm_start.state[4], uint(s.worth) * 5u);
        soundPlay(SoundUp, 0.35, 1.4 + 0.1 * min(s.worth, 6.0));
        despawn e;
        return;
    }
    float pull = 170.0 + 12.0 * float(swarm_start.state[6]);
    if (swarm_start.state[7] == 0u && far < pull) m.vel += toShip / max(far, 1e-3) * 2600.0 * dt;
    m.vel *= exp(-3.0 * dt);
    m.at += m.vel * dt;
}

/// A thread a spark: it flies out, slowing, until it runs out.
system swarm_sparks
    after swarm_foes
    each entity e (inout Motion m, inout Life l) with Spark
{
    l.age += dt;
    if (l.age >= l.span) {
        despawn e;
        return;
    }
    m.at += m.vel * dt;
    m.vel *= exp(-5.0 * dt);
}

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

// ── Draws ───────────────────────────────────────────────────────────────────────────────────────────────────────────

/// A thread a thing: its draw rect, round where it is, with room for its glow.
system swarm_place
    after swarm_spawn, swarm_gems, swarm_sparks
    each entity e (in Motion m, in Radius r, inout DrawRect d)
{
    float3 view = swarmView();
    float reach = r.r * 2.5 + 4.0;
    d.rect = float4(view.xy + (m.at - reach) * view.z, float2(2.0 * reach, 2.0 * reach) * view.z);
}

/// One thread: the floor and the HUD over the whole target, and what the HUD shows.
system swarm_hud
    after swarm_place
    once
{
    if (swarm_start.state[0] == 0u) return;
    uint ship = swarm_start.state[1] - 1u;
    uint floor = swarm_start.state[2] - 1u;
    uint hud = swarm_start.state[3] - 1u;
    if (!has<Hud>(hud) || !has<Health>(ship)) return;
    at<DrawRect>(floor)->rect = float4(0.0, 0.0, screenSize);
    at<DrawRect>(hud)->rect = float4(0.0, 0.0, screenSize);

    Health h = get<Health>(ship);
    Pilot p = get<Pilot>(ship);
    Motion m = get<Motion>(ship);
    Hud* out = at<Hud>(hud);
    out->bars = float4(h.hp / h.most, float(swarm_start.state[5]) / swarmNeed(swarm_start.state[6]),
        float(swarm_start.state[6]), float(swarm_start.state[7]));
    out->counts = float4(float(swarm_start.state[4]), float(max(swarm_start.state[8], swarm_start.state[4])),
        float(swarm_start.state[9]), swarm_start.clock[0]);
    out->aim = float4(m.at + p.aim * 90.0, 1.0 - p.dashCool / 0.9, 1.0 - p.nova / 4.0);
}
