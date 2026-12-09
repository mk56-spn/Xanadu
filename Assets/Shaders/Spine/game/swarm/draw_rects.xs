module game.swarm.draw_rects;
use game.swarm.swarm;
use game.swarm.spawner;
use game.swarm.gems;
use game.swarm.sparks;

/// A thread a thing: its draw rect, round where it is, with room for its glow.
system swarm_place
    after swarm_spawn, swarm_gems, swarm_sparks
    each entity e (in Motion m, in Radius r, inout DrawRect d)
{
    float3 view = swarmView();
    float reach = r.r * 2.5 + 4.0;
    d.rect = float4(view.xy + (m.at - reach) * view.z, float2(2.0 * reach, 2.0 * reach) * view.z);
}
