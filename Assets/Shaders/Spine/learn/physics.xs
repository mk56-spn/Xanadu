module learn.physics;
using engine.physics as physics;
using engine.touch as touch;
using engine.touch_points as points;
using engine.input as input;
using engine.text as text;

// engine.physics: a pyramid that stands, a rope bridge, a soft body, a crate on a joint that breaks when you pull hard, and a
// seesaw. Grab anything with the pointer and throw it. Space throws a ball at the pyramid. A sleeping body is dimmer, and a
// hard hit flashes white.

component Paint { float3 colour; }
component Flash { float until; }
tag Hand;
tag Tally;

prefab Block : physics.Body { Paint(float3(0.86, 0.55, 0.24)); Flash; DrawRect; DrawOrder(2); }
prefab Solid : physics.Wall { Paint(float3(0.25, 0.28, 0.34)); Flash; DrawRect; DrawOrder(3); }
prefab Grip : physics.Mover { Hand; touch.Shape(layers: 0, touches: 0); }
prefab Screen { FillsTarget; DrawOrder(0); }
prefab Readout : text.TextLine { Tally; DrawRect(float4(40, 20, 1840, 48)); DrawOrder(4); }

singleton Background : Screen { }
singleton Grab { Entity hand; Entity held; }
singleton Counts { uint hits; uint broken; }

const float Floor = 1000;
const uint PyramidRows = 10;

void Start()
{
    SpawnRoom();
    SpawnPyramid();
    SpawnBridge();
    SpawnHanging();
    SpawnSeesaw();
    physics.spawnSoftBody(float3(1450, 400, 0), float2(170, 130), 7, 5, 3, 7);
}

/// The same from run to run and at any frame rate: engine.input gives each press to the step it was made in.
void FixedStep()
{
    MoveHand();
    GrabShapes();
    LetGo();
    ThrowBall();
    physics.Step();
    FlashHits();
    CountHits();
    CountBroken();
    DressRopes();
    DressSoftBodies();
}

void Frame()
{
    PlaceRects();
    WriteTally();
    text.Layout();
}

touch.Shape shapeOf(float2 half, float radius)
{
    touch.Shape s = {};
    s.half = float3(half, 0);
    s.radius = radius;
    s.layers = 1;
    s.touches = 1;
    return s;
}

void spawnSolid(float2 at, float2 half) { cmd.Spawn(Solid, touch.Position(float3(at, 0)), shapeOf(half, 0)); }

void SpawnRoom()
{
    Entity hand = cmd.Spawn(Grip);
    Grab.hand = hand;
    cmd.Spawn(Readout);
    spawnSolid(float2(960, Floor + 60), float2(1100, 60));
    spawnSolid(float2(-60, 400), float2(60, 900));
    spawnSolid(float2(1980, 400), float2(60, 900));
}

void SpawnPyramid()
{
    for (uint row = 0; row < PyramidRows; row++)
        for (uint i = 0; i < PyramidRows - row; i++)
            cmd.Spawn(Block, touch.Position(float3(150 + 21 * row + 42 * i, Floor - 20 - 40 * float(row), 0)), shapeOf(float2(20, 20), 0));
}

void SpawnBridge()
{
    Entity left = cmd.Spawn(Solid, touch.Position(float3(700, 760, 0)), shapeOf(float2(14, 240), 0));
    Entity right = cmd.Spawn(Solid, touch.Position(float3(1240, 760, 0)), shapeOf(float2(14, 240), 0));
    physics.Rope r = physics.spawnRope(float3(714, 530, 0), float3(1226, 530, 0), 16, 7, 4);
    cmd.Add(r.first, physics.hinge(left, r.start, float3(14, -230, 0)));
    cmd.Add(r.last, physics.hinge(right, r.end, float3(-14, -230, 0)));
    for (uint i = 0; i < 3; i++) cmd.Spawn(Block, touch.Position(float3(900 + 70 * float(i), 440, 0)), shapeOf(float2(18, 14), 6), Paint(float3(0.35, 0.68, 0.5)));
}

/// A crate on a rope. The rope's top joint breaks under a force of 6000, some 5 times what hangs from it.
void SpawnHanging()
{
    Entity beam = cmd.Spawn(Solid, touch.Position(float3(480, 120, 0)), shapeOf(float2(60, 10), 0));
    Entity crate = cmd.Spawn(Block, touch.Position(float3(480, 300, 0)), shapeOf(float2(34, 34), 0), Paint(float3(0.85, 0.3, 0.32)));
    physics.Rope r = physics.spawnRope(float3(480, 130, 0), float3(480, 266, 0), 5, 5, 0.3);
    physics.Joint top = physics.hinge(r.first, float3(0, 10, 0), r.start);
    top.breaks = 6000;
    cmd.Add(beam, top);
    cmd.Add(r.last, physics.hinge(crate, r.end, float3(0, -34, 0)));
}

void SpawnSeesaw()
{
    Entity post = cmd.Spawn(Solid, touch.Position(float3(1600, 960, 0)), shapeOf(float2(8, 40), 0));
    Entity plank = cmd.Spawn(Block, touch.Position(float3(1600, 905, 0)), shapeOf(float2(190, 8), 0), Paint(float3(0.5, 0.45, 0.8)));
    cmd.Add(plank, physics.hinge(post, float3(0), float3(0, -55, 0)));
}

/// The hand is a body that nothing stops: it goes where the pointer is by its velocity, so what it holds is thrown with it.
void MoveHand(ref physics.Velocity v, in touch.Position p, Hand)
{
    v.velocity = (float3(input.Pointer.position, 0) - p.position) / dt;
}

void GrabShapes()
{
    if ((input.Pointer.pressed & 1) == 0) return;
    touch.CastHit hit;
    float3 at = float3(input.Pointer.position, 0);
    if (!touch.ballCast(at, at, 4, 1, hit) || !has<physics.Mass>(hit.entity)) return;
    float3 anchor = points.unturned(get<touch.Rotation>(hit.entity).rotation, at - get<touch.Position>(hit.entity).position);
    cmd.Add(hit.entity, physics.spring(Grab.hand, anchor, float3(0), 0, 5, 1));
    Grab.held = hit.entity;
}

void LetGo()
{
    if ((input.Pointer.released & 1) == 0 || !has<physics.Mass>(Grab.held)) return;
    cmd.Remove(Grab.held, physics.Joint(Grab.hand));
}

void ThrowBall()
{
    if (!input.keyPressed(input.KeySpace)) return;
    cmd.Spawn(Block, touch.Position(float3(640, 480, 0)), shapeOf(float2(0, 0), 26), Paint(float3(0.9, 0.85, 0.7)), physics.Mass(mass: 6), physics.Velocity(float3(-1400, 500, 0)));
}

void FlashHits(ref Flash f, physics.Mass, physics.Hit[] hits) { for (uint i = 0; i < hits.count; i++) if (hits[i].speed > 300) f.until = GameClock.time + 0.12; }
void CountHits(physics.Hit h) { Counts.hits++; }
void CountBroken(physics.JointBroke b) { Counts.broken++; }

void DressRopes(Entity e, physics.RopeLink, !Paint) { cmd.Add(e, Paint(float3(0.75, 0.65, 0.45)), Flash(0), DrawRect(float4(0)), DrawOrder(2)); }
void DressSoftBodies(Entity e, physics.SoftPoint, !Paint) { cmd.Add(e, Paint(float3(0.25, 0.7, 0.85)), Flash(0), DrawRect(float4(0)), DrawOrder(2)); }

/// How far a shape is drawn past its own size: a soft body's balls reach over their gaps, so that it looks like one thing.
float drawnPast(Entity e) { return has<physics.SoftPart>(e) ? get<touch.Shape>(e).radius * 1.15 : 0; }

void PlaceRects(Entity e, ref DrawRect r, in touch.Position p, in touch.Shape s, Paint)
{
    float reach = length(s.half.xy) + s.radius + drawnPast(e) + 1;
    r = DrawRect(float4(p.position.xy - reach, reach * 2, reach * 2));
}

void WriteTally(ref text.Text t, Tally)
{
    text.textClear(t);
    text.textAdd(t, "BODIES ");
    text.textAdd(t, physics.Physics.bodies);
    text.textAdd(t, "   AWAKE ");
    text.textAdd(t, physics.Physics.awake);
    text.textAdd(t, "   HITS ");
    text.textAdd(t, Counts.hits);
    text.textAdd(t, "   BROKEN ");
    text.textAdd(t, Counts.broken);
}

colour BackgroundLook(Background, Pixel px) { return float4(0.035, 0.04, 0.06, 1); }

colour BodyLook(Entity e, in touch.Shape s, in touch.Rotation q, in Paint c, in Flash f, Pixel px)
{
    float2 at = points.unturned(q.rotation, float3(px.local, 0)).xy;
    float2 o = abs(at) - s.half.xy;
    float distance = length(max(o, float2(0))) + min(max(o.x, o.y), 0) - s.radius - drawnPast(e);
    float3 colour = c.colour;
    if (has<physics.Rest>(e) && get<physics.Rest>(e).seconds >= physics.SleepAfter) colour *= 0.7;
    if (GameClock.time < f.until) colour = float3(1, 0.97, 0.9);
    // A rim and a line from the middle, so that a turn shows.
    if (!has<physics.SoftPart>(e)) colour *= distance > -2.5 || (has<physics.Mass>(e) && s.half.x == s.half.y && abs(at.y) < 1.5 && at.x > 0) ? 0.55 : 1;
    return float4(colour, saturate(0.5 - distance));
}
