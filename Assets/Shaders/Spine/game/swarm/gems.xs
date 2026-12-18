module game.swarm.gems;
use game.swarm.swarm;
use game.swarm.foes;
use engine.sound;
import xanadu.art;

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
        soundPlayAt(SoundUp, 0.35, 1.4 + 0.1 * min(s.worth, 6.0), soundPan(m.at.x, SwarmWidth));
        despawn e;
        return;
    }
    float pull = 170.0 + 12.0 * float(swarm_start.state[6]);
    if (swarm_start.state[7] == 0u && far < pull) m.vel += toShip / max(far, 1e-3) * 2600.0 * dt;
    m.vel *= exp(-3.0 * dt);
    m.at += m.vel * dt;
}

/// A gem: a spinning diamond, green, gold when worth more; blinking before it goes.
system swarm_gem_look
    each fragment px of entity e (in Life l, in Stats s, in Radius r) with Gem
{
    ItemInput i = itemInput(px);
    float size = r.r * swarmView().z;
    colour body = s.worth >= 4.0 ? colour(1.0, 0.8, 0.25) : s.worth >= 2.0 ? colour(0.3, 0.75, 1.0) : colour(0.35, 1.0, 0.55);
    float shown = l.span - l.age < 4.0 ? step(0.5, frac(l.age * 4.0)) : 1.0;
    colour c = colours.transparent;
    c.paint(Circle(size).haloed(size * 1.2, 2.0), body.withAlpha(0.4 * shown));
    c.paint(Rhombus(float2(size * 1.1, size * 1.6)).rotated(sin(time * 3.0 + l.age) * 0.6), body.withAlpha(shown));
    merge c into e.target with blend mix;
}
