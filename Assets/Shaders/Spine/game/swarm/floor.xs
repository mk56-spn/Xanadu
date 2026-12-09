module game.swarm.floor;
use game.swarm.swarm;
import xanadu.art;

/// The floor: a dark grid, the field's edge, and dark bars round it where the target is not 16:9.
system swarm_floor_look
    each fragment px of entity e with SwarmFloor
{
    float2 f = swarmField(px);
    float k = swarmView().z;
    float3 base = lerp(float3(0.035, 0.04, 0.07), float3(0.015, 0.015, 0.03), saturate(length(f / float2(SwarmWidth, SwarmHeight) - 0.5) * 1.4));
    float2 cell = abs(frac(f / 64.0 + 0.5) - 0.5) * 64.0;
    float line = 1.0 - saturate(min(cell.x, cell.y) * k - 0.5);
    base += line * float3(0.03, 0.04, 0.07);
    float edge = Box(float2(SwarmWidth, SwarmHeight)).distance(f - float2(SwarmWidth, SwarmHeight) * 0.5);
    base += float3(0.2, 0.35, 0.6) * sdf.stroked(edge * k, 2.0);
    if (edge > 0.0) base = float3(0.0, 0.0, 0.0);
    merge float4(base, 1.0) into e.target with blend mix;
}
