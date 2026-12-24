module learn.touch;
using engine.touch as touch;
using engine.place as place;
using engine.text as text;

// engine.touch: a shape is gold while it touches another and flashes white when a touch starts.
// The row at the top stands still, in pairs that touch and pairs that only nearly do. Below, shapes drift through each
// other over a wall that is told about nothing and so never lights up.

component Velocity { float2 velocity; }
component Flash { float until; }
tag Tally;

prefab Body { place.Position; touch.Shape; Flash; DrawRect; DrawOrder(2); }
prefab Drifter : Body { Velocity; }
prefab Wall : Body { touch.Shape(half: float3(520, 14, 0), touches: 0); DrawOrder(1); }
prefab Screen { FillsTarget; DrawOrder(0); }
prefab Readout : text.TextLine { Tally; DrawRect(float4(40, 20, 1840, 48)); DrawOrder(3); }

singleton Background : Screen { }
singleton Changes { uint started; uint ended; }

const uint DrifterCount = 90;
const float DriftTop = 300;

void Start()
{
    SpawnScreen();
    SpawnStillPairs();
    SpawnDrifters();
}

void FixedStep()
{
    DriftShapes();
    touch.FindTouches();
    FlashStarts();
    CountStarts();
    CountEnds();
}

void Frame()
{
    WriteTally();
    text.Layout();
}

void SpawnScreen()
{
    cmd.Spawn(Readout);
    cmd.Spawn(Wall, place.Position(float3(960, 690, 0)), DrawRect(float4(440, 676, 1040, 28)));
}

touch.Shape shapeOf(float2 half, float radius)
{
    touch.Shape s = {};
    s.half = float3(half, 0);
    s.radius = radius;
    return s;
}

float4 rectAround(float2 centre, touch.Shape s)
{
    float2 reach = s.half.xy + s.radius;
    return float4(centre - reach, reach * 2);
}

void spawnStill(float2 at, float2 half, float radius)
{
    touch.Shape s = shapeOf(half, radius);
    cmd.Spawn(Body, s, place.Position(float3(at, 0)), DrawRect(rectAround(at, s)));
}

/// Pairs of circles, boxes, a circle at a box's corner, and rounded boxes: the first of each two touches, the second not.
void SpawnStillPairs()
{
    spawnStill(float2(90, 180), float2(0, 0), 40);
    spawnStill(float2(166, 180), float2(0, 0), 40);
    spawnStill(float2(270, 180), float2(0, 0), 40);
    spawnStill(float2(356, 180), float2(0, 0), 40);

    spawnStill(float2(500, 180), float2(40, 40), 0);
    spawnStill(float2(576, 200), float2(40, 40), 0);
    spawnStill(float2(690, 180), float2(40, 40), 0);
    spawnStill(float2(776, 200), float2(40, 40), 0);

    spawnStill(float2(900, 160), float2(40, 40), 0);
    spawnStill(float2(958, 218), float2(0, 0), 30);
    spawnStill(float2(1070, 160), float2(40, 40), 0);
    spawnStill(float2(1134, 224), float2(0, 0), 30);

    spawnStill(float2(1280, 180), float2(30, 20), 20);
    spawnStill(float2(1374, 216), float2(30, 20), 20);
    spawnStill(float2(1530, 180), float2(30, 20), 20);
    spawnStill(float2(1632, 230), float2(30, 20), 20);
}

/// Circles, boxes and rounded boxes of many sizes, and one far larger than the rest.
[Threads(DrifterCount)]
void SpawnDrifters(uint i)
{
    float3 pick = frac(float3(i * 0.754877 + 0.17, i * 0.569840 + 0.31, i * 0.381966 + 0.07));
    float2 at = float2(60 + pick.x * 1800, DriftTop + 40 + pick.y * (screenSize.y - DriftTop - 80));
    float heading = pick.z * 6.2831853, speed = 30 + 60 * frac(i * 0.137);
    touch.Shape s = shapeOf(float2(0, 0), 10 + 26 * pick.z * pick.z);
    if (i % 3 == 1) s = shapeOf(float2(10 + 30 * pick.y, 10 + 20 * pick.x), 0);
    if (i % 3 == 2) s = shapeOf(float2(8 + 20 * pick.x, 4 + 12 * pick.z), 10);
    if (i == 0) { s = shapeOf(float2(0, 0), 140); at = float2(420, 800); }
    cmd.Spawn(Drifter, s, place.Position(float3(at, 0)), DrawRect(rectAround(at, s)), Velocity(float2(cos(heading), sin(heading)) * speed));
}

void DriftShapes(ref place.Position p, ref Velocity v, ref DrawRect r, in touch.Shape s)
{
    float2 reach = s.half.xy + s.radius;
    float2 at = p.position.xy + v.velocity * dt;
    float2 low = float2(0, DriftTop) + reach, high = screenSize - reach;
    if (at.x < low.x || at.x > high.x) v.velocity.x = -v.velocity.x;
    if (at.y < low.y || at.y > high.y) v.velocity.y = -v.velocity.y;
    at = clamp(at, low, high);
    p.position = float3(at, 0);
    r = DrawRect(rectAround(at, s));
}

void FlashStarts(ref Flash f, touch.TouchStarted[] started) { f.until = gameTime + 0.2; }
void CountStarts(touch.TouchStarted t) { Changes.started++; }
void CountEnds(touch.TouchEnded t) { Changes.ended++; }

void WriteTally(ref text.Text t, Tally)
{
    text.textClear(t);
    text.textAdd(t, "CONTACTS ");
    text.textAdd(t, touch.Touches.count);
    text.textAdd(t, "   STARTED ");
    text.textAdd(t, Changes.started);
    text.textAdd(t, "   ENDED ");
    text.textAdd(t, Changes.ended);
}

colour BackgroundLook(Background, Pixel px) { return float4(0.035, 0.04, 0.06, 1); }

colour BodyLook(Entity e, in touch.Shape s, in Flash f, Pixel px)
{
    float2 q = abs(px.local) - s.half.xy;
    float distance = length(max(q, float2(0))) + min(max(q.x, q.y), 0) - s.radius;
    float3 colour = s.touches == 0 ? float3(0.25, 0.28, 0.34) : float3(0.2, 0.45, 0.75);
    if (touch.touchCount(e) > 0) colour = float3(0.95, 0.68, 0.15);
    if (gameTime < f.until) colour = float3(1, 0.97, 0.9);
    // A rim, so that shapes over one another stay apart.
    colour *= distance > -2.5 ? 1 : 0.6;
    return float4(colour, saturate(0.5 - distance) * 0.9);
}
