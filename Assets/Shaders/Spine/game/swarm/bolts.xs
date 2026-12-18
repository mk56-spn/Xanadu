module game.swarm.bolts;
use game.swarm.swarm;
use game.swarm.ship;
use game.swarm.grid;
use engine.sound;
import xanadu.art;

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
                soundPlayAt(SoundHit, 0.35, 0.9 + 0.5 * swarmRoll(e.id, 30u), soundPan(m.at.x, SwarmWidth));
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

/// A bolt: a hot streak along its flight, added onto what is under it.
system swarm_bolt_look
    each fragment px of entity e (in Motion m, in Radius r) with Bolt
{
    ItemInput i = itemInput(px);
    float k = swarmView().z;
    float2 along = normalize(m.vel) * r.r * k;
    Line streak = Line(-along * 1.6, along * 0.6, r.r * k * 0.7);
    colour c = colours.transparent;
    c.paint(streak.haloed(r.r * k * 1.4, 2.0), colour(0.4, 0.8, 1.0, 0.6));
    c.paint(streak, colour(0.85, 0.97, 1.0));
    merge c into e.target with blend mix;
}
