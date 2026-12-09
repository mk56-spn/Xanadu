module game.swarm.sparks;
use game.swarm.swarm;
use game.swarm.foes;
import xanadu.art;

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

/// A spark: a soft dot in its colour, fading out.
system swarm_spark_look
    each fragment px of entity e (in Life l, in Tint t, in Radius r) with Spark
{
    ItemInput i = itemInput(px);
    float size = r.r * swarmView().z;
    float left = 1.0 - saturate(l.age / l.span);
    colour c = colours.transparent;
    c.paint(Circle(size * left).haloed(size * 1.5, 2.0), t.colour.withAlpha(left));
    c.paint(Circle(size * left * 0.6), colours.white.withAlpha(left));
    merge c into e.target with blend mix;
}
