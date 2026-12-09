module game.swarm.hud;
use game.swarm.swarm;
use game.swarm.draw_rects;
import xanadu.art;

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

/// A segment display's distance: `value` in digits `h` tall, its first digit's middle-left at the origin.
float swarmDigits(float2 p, uint value, float h)
{
    static const uint shapes[10] = { 0x3Fu, 0x06u, 0x5Bu, 0x4Fu, 0x66u, 0x6Du, 0x7Du, 0x07u, 0x7Fu, 0x6Fu };
    uint digits = 1u;
    for (uint v = value; v >= 10u; v /= 10u) digits++;
    float w = h * 0.55, t = h * 0.12, step = w + h * 0.3;
    uint place = uint(clamp(floor(p.x / step), 0.0, float(digits - 1u)));
    uint d = value;
    for (uint k = place + 1u; k < digits; k++) d /= 10u;
    uint lit = shapes[d % 10u];
    float2 q = p - float2((float(place) + 0.5) * step, 0.0);
    float best = 1e9;
    float2 across = float2(w, t), down = float2(t, h * 0.5);
    if ((lit & 1u) != 0u) best = min(best, Box(across, t * 0.5).distance(q - float2(0.0, -h * 0.5)));
    if ((lit & 2u) != 0u) best = min(best, Box(down, t * 0.5).distance(q - float2(w * 0.5, -h * 0.25)));
    if ((lit & 4u) != 0u) best = min(best, Box(down, t * 0.5).distance(q - float2(w * 0.5, h * 0.25)));
    if ((lit & 8u) != 0u) best = min(best, Box(across, t * 0.5).distance(q - float2(0.0, h * 0.5)));
    if ((lit & 16u) != 0u) best = min(best, Box(down, t * 0.5).distance(q - float2(-w * 0.5, h * 0.25)));
    if ((lit & 32u) != 0u) best = min(best, Box(down, t * 0.5).distance(q - float2(-w * 0.5, -h * 0.25)));
    if ((lit & 64u) != 0u) best = min(best, Box(across, t * 0.5).distance(q));
    return best;
}

/// The HUD: health bottom left, experience along the top with the level, score top left, best top right, the dash and
/// nova readiness under the health, a reticle at the aim, and red over everything while dead.
system swarm_hud_look
    each fragment px of entity e (in Hud h) with SwarmHud
{
    float2 f = swarmField(px);
    float soft = 1.0 / swarmView().z;
    colour c = colours.transparent;

    float xp = Box(float2(SwarmWidth - 80.0, 6.0), 3.0).distance(f - float2(SwarmWidth * 0.5, 22.0));
    c.paint(sdf.filled(xp, soft), colour(1.0, 1.0, 1.0, 0.12));
    c.paint(sdf.filled(xp, soft) * step(f.x, 40.0 + (SwarmWidth - 80.0) * saturate(h.bars.y)), colour(0.35, 1.0, 0.55));
    c.paint(sdf.filled(swarmDigits(f - float2(SwarmWidth * 0.5 - 20.0, 60.0), uint(h.bars.z), 30.0), soft), colour(0.35, 1.0, 0.55));

    c.paint(sdf.filled(swarmDigits(f - float2(40.0, 70.0), uint(h.counts.x), 36.0), soft), colours.white);
    c.paint(sdf.filled(swarmDigits(f - float2(SwarmWidth - 260.0, 70.0), uint(h.counts.y), 24.0), soft), colour(1.0, 0.8, 0.25, 0.8));

    float hp = Box(float2(360.0, 16.0), 8.0).distance(f - float2(220.0, SwarmHeight - 60.0));
    c.paint(sdf.filled(hp, soft), colour(1.0, 1.0, 1.0, 0.12));
    c.paint(sdf.filled(hp, soft) * step(f.x, 40.0 + 360.0 * saturate(h.bars.x)), lerp(colour(1.0, 0.3, 0.25), colour(0.3, 0.9, 1.0), saturate(h.bars.x * 1.6 - 0.3)));
    for (uint k = 0u; k < 2u; k++) {
        float ready = saturate(k == 0u ? h.aim.z : h.aim.w);
        float2 at = float2(56.0 + 40.0 * float(k), SwarmHeight - 100.0);
        float dot = Circle(13.0).distance(f - at);
        c.paint(sdf.stroked(dot, 2.0, soft), colour(1.0, 1.0, 1.0, 0.35));
        c.paint(sdf.filled(dot + 13.0 * (1.0 - ready), soft), ready >= 1.0 ? colours.white : colour(1.0, 1.0, 1.0, 0.4));
    }

    float reticle = Circle(10.0).distance(f - h.aim.xy);
    c.paint(sdf.stroked(reticle, 2.0, soft), colour(1.0, 1.0, 1.0, 0.5));

    if (h.bars.w == 1.0) {
        c.paint(1.0, colour(0.35, 0.0, 0.02, 0.55));
        c.paint(sdf.filled(swarmDigits(f - float2(SwarmWidth * 0.5 - 120.0, SwarmHeight * 0.5), uint(h.counts.x), 90.0), soft), colours.white);
    }
    merge c into e.target with blend mix;
}
