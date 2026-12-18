module game.swarm.foes;
use game.swarm.swarm;
use game.swarm.bolts;
use game.swarm.grid;
use engine.sound;
import xanadu.art;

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
        soundPlayAt(SoundSelect, 0.5, clamp(18.0 / r.r, 0.5, 1.8), soundPan(m.at.x, SwarmWidth));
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

/// A grunt: a round red body with a dark core, flashing white when hit.
system swarm_grunt_look
    each fragment px of entity e (in Health h, in Tint t, in Radius r) with Grunt
{
    ItemInput i = itemInput(px);
    float size = r.r * swarmView().z;
    colour body = lerp(t.colour, colours.white, saturate(1.0 - h.hurt / 0.08));
    colour c = colours.transparent;
    c.paint(Circle(size).haloed(size * 0.9, 2.0), body.withAlpha(0.35));
    c.paint(Star(8.0, size, 0.25).rotated(time * 2.0), body);
    c.paint(Circle(size * 0.45), colour(body.rgb * 0.3));
    merge c into e.target with blend mix;
}

/// A runner: a yellow arrowhead pointing where it goes.
system swarm_runner_look
    each fragment px of entity e (in Motion m, in Health h, in Tint t, in Radius r) with Runner
{
    ItemInput i = itemInput(px);
    float size = r.r * swarmView().z;
    colour body = lerp(t.colour, colours.white, saturate(1.0 - h.hurt / 0.08));
    colour c = colours.transparent;
    c.paint(Circle(size).haloed(size * 1.2, 2.0), body.withAlpha(0.3));
    c.paint(Triangle(size * 1.2).rotated(atan2(m.vel.y, m.vel.x) - 1.5707963), body);
    merge c into e.target with blend mix;
}

/// A brute: a violet hexagon with a ring that empties as it is hurt.
system swarm_brute_look
    each fragment px of entity e (in Health h, in Tint t, in Radius r) with Brute
{
    ItemInput i = itemInput(px);
    float k = swarmView().z;
    float size = r.r * k;
    colour body = lerp(t.colour, colours.white, saturate(1.0 - h.hurt / 0.08));
    colour c = colours.transparent;
    c.paint(Circle(size).haloed(size * 0.8, 2.0), body.withAlpha(0.35));
    c.paint(Polygon(6.0, size).rotated(time * 0.4), colour(body.rgb * 0.45));
    c.paint(Polygon(6.0, size).rotated(time * 0.4).stroked(3.0 * k + 1.0), body);
    float2 q = i.canvas.centred;
    float round = frac(atan2(q.x, -q.y) / 6.2831853 + 1.0);
    float ring = Circle(size * 1.3).stroked(3.0 * k + 1.0);
    c.paint(ring * step(round, h.hp / h.most), body);
    merge c into e.target with blend mix;
}
