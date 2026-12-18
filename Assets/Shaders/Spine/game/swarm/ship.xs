module game.swarm.ship;
use game.swarm.swarm;
use game.swarm.grid;
use engine.input;
use engine.sound;
import xanadu.art;

// ── The ship ────────────────────────────────────────────────────────────────────────────────────────────────────────

/// The ship: flown by the stick, dashing on Space, hurt by what touched it last frame, firing on its own at the pointer
/// or where the second stick points (more bolts, faster, with each level) and letting off a ring of them on a nova.
system swarm_ship
    after swarm_grid_fill
    each entity e (inout Motion m, inout Health h, inout Pilot p, in Radius r) with SwarmHero
{
    h.hurt += dt;
    uint taken = swarm_start.state[10];
    swarm_start.state[10] = 0u;
    if (swarm_start.state[7] != 0u) {
        m.vel = float2(0.0, 0.0);
        return;
    }

    float2 stick = float2(0.0, 0.0);
    float2 pointer = m.at + p.aim;
    bool nova = false, dash = false;
    uint input = input_ingest.state[0];
    if (input != 0u && has<Actions>(input - 1u)) {
        Actions a = get<Actions>(input - 1u);
        Pointer ptr = get<Pointer>(input - 1u);
        float3 view = swarmView();
        stick = actionStick(a);
        pointer = (ptr.at - view.xy) / max(view.z, 1e-4);
        if (length(actionStick2(a)) > 0.3) pointer = m.at + actionStick2(a) * 100.0;
        nova = actionHeld(a, SwarmNova);
        dash = actionPressed(a, SwarmDash);
    }

    // Flying, and dashing.
    p.dash = max(p.dash - dt, 0.0);
    p.dashCool = max(p.dashCool - dt, 0.0);
    if (dash && p.dashCool <= 0.0) {
        float2 along = length(stick) > 0.1 ? normalize(stick) : (length(m.vel) > 1.0 ? normalize(m.vel) : normalize(p.aim));
        m.vel = along * 1700.0;
        soundPlay(SoundDown, 0.6, 1.4);
        p.dash = 0.16;
        p.dashCool = 0.9;
    }
    if (p.dash <= 0.0)
        m.vel += (stick * 460.0 - m.vel) * min(1.0, 14.0 * dt);
    m.at = clamp(m.at + m.vel * dt, float2(r.r, r.r), float2(SwarmWidth, SwarmHeight) - r.r);

    // Hurt, unless dashing; a little health back each second.
    if (taken > 0u && p.dash <= 0.0) {
        if (h.hurt > 0.25) soundPlay(SoundError, 0.5, 1.0);
        h.hp -= float(taken) * 0.01;
        h.hurt = 0.0;
    }
    h.hp = min(h.most, h.hp + 1.0 * dt);
    if (h.hp <= 0.0) {
        h.hp = 0.0;
        swarm_start.state[7] = 1u;
        swarm_start.state[8] = max(swarm_start.state[8], swarm_start.state[4]);
        soundPlay(SoundBack, 1.0, 0.5);
        return;
    }

    // Aim, and fire.
    float2 toPointer = pointer - m.at;
    if (length(toPointer) > 4.0) p.aim = normalize(toPointer);
    uint level = swarm_start.state[6];
    float bite = 10.0 + 2.5 * float(level);
    p.fire -= dt;
    if (p.fire <= 0.0) {
        p.fire = max(0.05, 0.2 - 0.012 * float(level));
        uint shots = 1u + min(level, 13u) / 2u;
        soundPlay(SoundTick, 0.3, 1.7 + 0.3 * swarmRoll(e.id ^ swarm_start.state[12], frameIndex));
        float turn = atan2(p.aim.y, p.aim.x);
        for (uint s = 0u; s < shots; s++) {
            float a = turn + (float(s) - 0.5 * float(shots - 1u)) * 0.09;
            float2 d = float2(cos(a), sin(a));
            let b = spawn;
            add Bolt to b;
            add Motion(at: m.at + d * r.r, vel: d * 1250.0 + m.vel * 0.3) to b;
            add Radius(6.0) to b;
            add Life(age: 0.0, span: 1.0) to b;
            add Stats(speed: 0.0, bite: bite, worth: 0.0) to b;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to b;
            add Target(FinalFrame) to b;
            add DrawOrder(4u) to b;
        }
    }
    p.nova = max(p.nova - dt, 0.0);
    if (nova && p.nova <= 0.0) {
        p.nova = 4.0;
        soundPlay(SoundUp, 0.9, 0.7);
        uint ring = 20u + 2u * min(level, 20u);
        for (uint s = 0u; s < ring; s++) {
            float a = 6.2831853 * float(s) / float(ring);
            float2 d = float2(cos(a), sin(a));
            let b = spawn;
            add Bolt to b;
            add Motion(at: m.at + d * r.r, vel: d * 900.0) to b;
            add Radius(7.0) to b;
            add Life(age: 0.0, span: 0.8) to b;
            add Stats(speed: 0.0, bite: bite * 2.0, worth: 0.0) to b;
            add DrawRect(rect: float4(0.0, 0.0, 0.0, 0.0)) to b;
            add Target(FinalFrame) to b;
            add DrawOrder(4u) to b;
        }
    }
}

/// The ship: a cyan dart round a bright core, its nose on the aim; white when hurt, brighter and stretched in a dash.
system swarm_ship_look
    each fragment px of entity e (in Health h, in Pilot p, in Radius r) with SwarmHero
{
    ItemInput i = itemInput(px);
    float k = swarmView().z;
    float size = r.r * k;
    float turn = atan2(p.aim.y, p.aim.x);
    float hit = saturate(1.0 - h.hurt / 0.2);
    float dashing = saturate(p.dash / 0.16);
    colour hull = lerp(colour(0.3, 0.9, 1.0), colours.white, max(hit, dashing * 0.6));

    colour c = colours.transparent;
    c.paint(Circle(size).haloed(size * 1.4, 2.0), hull.withAlpha(SwarmGlow + 0.3 * dashing));
    c.paint(Triangle(size).rotated(turn - 1.5707963), hull);
    c.paint(Circle(size * 0.35), colours.white);
    c.paint(Circle(size * 1.25).stroked(1.5 * k + 1.0), hull.withAlpha(0.5 * (1.0 - h.hp / h.most)));
    merge c into e.target with blend mix;
}
