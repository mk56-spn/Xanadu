module learn.collide;
use engine.collide;
use engine.item;
import xanadu.art;

// Collision detection (Docs/xslang/spine.md §9.4k): moving circles and boxes bounce off the screen edges and each
// other; CollisionStarted flashes a shape gold, CollisionEnded tints it blue, and CollisionStayed keeps separating
// contacts resolved. Open `./run.sh shaders --open=Spine/learn/collide` and watch the shapes rebound and change colour.

public tag CollideBoard;

component Velocity {
    float2 vel;
}

component DemoTint {
    float3 base;
    uint startedAt;
    uint endedAt;
    uint pad;
}

const uint ShapeCount = 10u;

system collide_demo_setup once
{
    list uint built[1];
    if (built[0] != 0u) return;
    built[0] = 1u;

    let board = spawn;
    add CollideBoard to board;
    add DrawRect(rect: float4(0.0, 0.0, screenSize.x, screenSize.y)) to board;
    add Target(FinalFrame) to board;
    add DrawOrder(0u) to board;

    for (uint i = 0u; i < ShapeCount; i++) {
        float t = float(i) / float(ShapeCount);
        float2 at = float2(screenSize.x * (0.16 + 0.68 * frac(t * 3.7 + 0.11)),
                           screenSize.y * (0.18 + 0.62 * frac(t * 5.3 + 0.37)));
        float2 dir = float2(cos(6.2831853 * (t * 2.0 + 0.15)), sin(6.2831853 * (t * 2.0 + 0.15)));
        float speed = 210.0 + 60.0 * frac(t * 7.0);
        float3 hue = 0.45 + 0.35 * cos(6.2831853 * (t + float3(0.0, 0.33, 0.67)));

        let e = spawn;
        add Position(at: float3(at, 0.0)) to e;
        add Velocity(vel: dir * speed) to e;
        add DemoTint(base: hue, startedAt: 0u, endedAt: 0u, pad: 0u) to e;
        add Target(FinalFrame) to e;
        add DrawOrder(1u) to e;
        if ((i % 3u) == 2u) {
            float2 half = float2(52.0, 40.0);
            add Box2D(half: half) to e;
            add DrawRect(rect: float4(at - half, half * 2.0)) to e;
        } else {
            float r = 38.0 + 18.0 * frac(t * 11.0);
            add Circle(radius: r) to e;
            add DrawRect(rect: float4(at - float2(r, r), float2(r, r) * 2.0)) to e;
        }
    }
}

system collide_demo_move
    each entity e (inout Position p, inout DrawRect r, inout Velocity v)
{
    float2 half = r.rect.zw * 0.5;
    float2 at = p.at.xy + v.vel * dt;
    float2 lo = half;
    float2 hi = screenSize - half;
    if (at.x < lo.x) { at.x = lo.x; v.vel.x = abs(v.vel.x); }
    if (at.x > hi.x) { at.x = hi.x; v.vel.x = -abs(v.vel.x); }
    if (at.y < lo.y) { at.y = lo.y; v.vel.y = abs(v.vel.y); }
    if (at.y > hi.y) { at.y = hi.y; v.vel.y = -abs(v.vel.y); }
    p.at = float3(at, 0.0);
    r.rect = float4(at - half, half * 2.0);
}

void collideDemoResolve(Entity a, Entity b, float3 normal) {
    float2 n = normal.xy;
    Velocity va = get<Velocity>(a);
    Velocity vb = get<Velocity>(b);
    float vn = dot(vb.vel - va.vel, n);
    if (vn < 0.0) {
        float push = 0.9 * vn;
        va.vel += push * n;
        vb.vel -= push * n;
        at<Velocity>(a)->vel = va.vel;
        at<Velocity>(b)->vel = vb.vel;
    }
}

system collide_demo_started each event c of CollisionStarted
{
    collideDemoResolve(c.a, c.b, c.normal);
    if (has<DemoTint>(c.a)) at<DemoTint>(c.a)->startedAt = frameIndex + 1u;
    if (has<DemoTint>(c.b)) at<DemoTint>(c.b)->startedAt = frameIndex + 1u;
}

system collide_demo_stayed each event c of CollisionStayed
{
    collideDemoResolve(c.a, c.b, c.normal);
}

system collide_demo_ended each event c of CollisionEnded
{
    if (has<DemoTint>(c.a)) at<DemoTint>(c.a)->endedAt = frameIndex + 1u;
    if (has<DemoTint>(c.b)) at<DemoTint>(c.b)->endedAt = frameIndex + 1u;
}

float3 collideDemoColour(DemoTint t, uint now) {
    float3 c = t.base;
    if (t.startedAt != 0u && now >= t.startedAt) {
        float age = float(now - t.startedAt);
        c = lerp(c, float3(1.0, 0.94, 0.72), exp(-age * 0.10));
        c += exp(-age * 0.16) * 0.35;
    }
    if (t.endedAt != 0u && now >= t.endedAt) {
        float age = float(now - t.endedAt);
        c = lerp(c, float3(0.25, 0.58, 1.0), 0.85 * exp(-age * 0.075));
    }
    return c;
}

system collide_demo_look_circle
    each fragment px of entity e (in Circle c, in DemoTint t)
{
    ItemInput i = itemInput(px);
    float2 d = (i.uv - float2(0.5)) * 2.0;
    float r = length(d);
    float alpha = 1.0 - smoothstep(0.92, 1.0, r);
    float3 rgb = collideDemoColour(t, frameIndex + 1u);
    rgb *= 0.72 + 0.28 * (1.0 - r * r);
    rgb += float3(0.18, 0.2, 0.24) * smoothstep(0.72, 0.9, r) * (1.0 - smoothstep(0.9, 1.0, r));
    merge float4(rgb, alpha) into e.target with blend mix;
}

system collide_demo_look_box
    each fragment px of entity e (in Box2D b, in DemoTint t)
{
    ItemInput i = itemInput(px);
    float2 d = abs(i.uv - float2(0.5)) * 2.0;
    float m = max(d.x, d.y);
    float alpha = 1.0 - smoothstep(0.96, 1.0, m);
    float3 rgb = collideDemoColour(t, frameIndex + 1u);
    rgb *= 0.68 + 0.32 * (1.0 - m * m);
    rgb += float3(0.18, 0.2, 0.24) * smoothstep(0.78, 0.9, m) * (1.0 - smoothstep(0.9, 1.0, m));
    merge float4(rgb, alpha) into e.target with blend mix;
}

system collide_demo_look_board
    each fragment px of entity e with CollideBoard
{
    ItemInput i = itemInput(px);
    float2 uv = i.uv;
    float3 rgb = float3(0.035, 0.04, 0.06) + float3(0.018, 0.02, 0.03) * (1.0 - uv.y);
    float2 g = frac(uv * float2(24.0, 13.5));
    float line = max(1.0 - smoothstep(0.0, 0.02, abs(g.x - 0.5)), 1.0 - smoothstep(0.0, 0.035, abs(g.y - 0.5)));
    rgb += float3(0.03, 0.035, 0.05) * (1.0 - line);
    float edge = min(min(uv.x, 1.0 - uv.x) * screenSize.x, min(uv.y, 1.0 - uv.y) * screenSize.y);
    rgb += float3(0.06, 0.08, 0.12) * (1.0 - smoothstep(0.0, 3.0, edge));
    merge float4(rgb, 1.0) into e.target with blend mix;
}
