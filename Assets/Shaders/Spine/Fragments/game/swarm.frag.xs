module game.swarm.frag;
use game.swarm;
use game.swarm_field;
import xanadu.art;

// SWARM's looks (Systems/game/swarm.xs): a look a kind, each drawn in its own rect round the thing (swarm_place); the
// floor and the HUD cover the target. Shapes measure in target pixels from the rect's middle, so sizes in field units
// are scaled by the view's pixels a unit.

static const float SwarmGlow = 0.55;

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

/// The field point under this pixel.
float2 swarmField(SpineFragmentInput px)
{
    float3 view = swarmView();
    return (px.screenUv * screenSize - view.xy) / view.z;
}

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
