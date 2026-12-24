module learn.camera;
using engine.camera as camera;
using engine.place as place;
using engine.input;
using engine.text as text;

// engine.camera in 2D. The gold runner follows a path over hills with 20,000 trees, of which only those in the picture are drawn. Three cameras
// take turns, five seconds each or by the keys 1 to 3: one goes after the runner and looks ahead, one keeps the runner and the blue chaser in the picture,
// one glides along a path of its own, far out. Space or a click shakes them.

const uint Trees = 20000;
const float Wide = 600000;          // of the world
const float Way = 54000;            // that the runner goes before starting again

component Colour { float3 colour; }
component Turn { uint n; }
tag Runner;
tag Chaser;
tag Tree;
tag Line;

prefab Thing { place.Position; camera.InWorld; DrawRect; Colour; }
prefab Screen { FillsTarget; DrawOrder(0); }
prefab Readout : text.TextLine { Line; DrawRect(float4(40, 24, 1840, 40)); DrawOrder(5); }
singleton Background : Screen { }
singleton Show { uint chosen; float along; }

void Start() { Build(); PlantTrees(); }

/// The ground's height at x, y down.
float groundAt(float x) { return 180 * sin(x * 0.0011) + 90 * sin(x * 0.0037 + 1); }

/// 0 to 1, another for every `i` and `which` (PCG).
float random(uint i, uint which)
{
    uint state = (i * 4 + which) * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28) + 4)) ^ state) * 277803737u;
    return float((word >> 22) ^ word) / 4294967296.0;
}

void Build()
{
    cmd.Spawn(Readout);
    Entity runner = cmd.Spawn(Thing, Runner, camera.InWorld(float2(56, 56)), camera.Framed(60), Colour(float3(1, 0.78, 0.25)), DrawOrder(4));
    cmd.Spawn(Thing, Chaser, camera.InWorld(float2(44, 44)), camera.Framed(60), Colour(float3(0.35, 0.65, 1)), DrawOrder(3));

    cmd.Spawn(camera.FlatCamera, Turn(0), camera.Camera(1, 0.8), camera.Follow(target: runner, dead: float3(60, 60, 0), ahead: 0.45, time: 0.35, offset: float3(0, -120, 0)));
    cmd.Spawn(camera.FlatCamera, Turn(1), camera.Camera(1, 0.8), camera.Frames(margin: 1.35, furthest: 0.25, closest: 1.6, time: 0.5));
    camera.Path sky;
    for (uint i = 0; i < 32; i++) sky.points[i] = float4(float(i) * 1800, i % 2 == 0 ? -500 : -100, 0, 0);
    sky.count = 32;
    sky.closed = false;
    Entity way = cmd.Spawn(sky);
    cmd.Spawn(camera.FlatCamera, Turn(2), camera.Camera(1, 0.8), camera.Flat(0.4), camera.OnPath(way, 0));
}

[Threads(Trees)] void PlantTrees(uint i)
{
    float x = random(i, 1) * Wide, tall = 90 + 170 * random(i, 2), wide = tall * 0.42;
    cmd.Spawn(Thing, Tree, place.Position(float3(x, groundAt(x) + 30 - tall * 0.5, 0)), camera.InWorld(float2(wide, tall)),
        Colour(lerp(float3(0.08, 0.2, 0.2), float3(0.2, 0.38, 0.26), random(i, 3))), DrawOrder(1));
}

void Frame()
{
    if (keyPressed(KeySpace) || (Pointer.pressed & 1) != 0) Hit();
    GoOn();
    Run();
    Chase();
    Choose();
    Glide();
    camera.Run();
    WriteLine();
    text.Layout();
}

void Hit() { camera.shake(0.7); }

void GoOn()
{
    Show.along += dt * 620;
    if (Show.along > Way) Show.along = 0;
    Show.chosen = keyPressed(Key1) ? 1 : keyPressed(Key2) ? 2 : keyPressed(Key3) ? 3 : Show.chosen;
}

/// Hops over the hills.
void Run(ref place.Position p, Runner)
{
    float x = Show.along + 600, hop = abs(sin(x * 0.0052));
    p.position = float3(x, groundAt(x) - 28 - 190 * hop, 0);
}

void Chase(ref place.Position p, Chaser)
{
    float x = Show.along + 600 - 500 - 420 * sin(time * 0.9);
    p.position = float3(x, groundAt(x) - 22, 0);
}

/// Which camera is in charge: the one with priority 2.
void Choose(ref camera.Camera c, in Turn t) { c.priority = t.n == (Show.chosen > 0 ? Show.chosen - 1 : uint(time / 5) % 3) ? 2 : 1; }

void Glide(ref camera.OnPath on) { on.at = Show.along / 1800; }

void WriteLine(ref text.Text t, Line)
{
    text.textClear(t);
    text.textAdd(t, "1 FOLLOW   2 KEEP BOTH   3 GLIDE   SPACE SHAKE");
}

colour BackgroundLook(Background, Pixel px)
{
    float2 at = camera.toWorld(px.uv * screenSize);
    float3 sky = lerp(float3(0.05, 0.07, 0.14), float3(0.32, 0.24, 0.32), saturate(px.uv.y));
    float down = at.y - groundAt(at.x), soft = 1 / camera.pixelsPerUnit();
    float3 ground = lerp(float3(0.13, 0.2, 0.16), float3(0.03, 0.05, 0.06), saturate(down / 500));
    return float4(lerp(sky, ground, saturate(down / soft + 0.5)), 1);
}

colour TreeLook(Tree, in Colour c, in DrawRect r, Pixel px)
{
    float2 p = px.uv;
    float half = p.y < 0.86 ? (0.08 + 0.42 * frac(p.y * 3.2) * (0.45 + 0.55 * p.y)) : 0.07;
    float edge = (half - abs(p.x - 0.5)) * r.rect.z;
    return float4(c.colour * (p.x < 0.5 ? 1.15 : 0.85), saturate(edge + 0.5));
}

colour BallLook(in Colour c, !Tree, in DrawRect r, Pixel px)
{
    float far = (0.5 - length(px.uv - 0.5)) * r.rect.z;
    return float4(c.colour * (0.75 + 0.35 * saturate(1 - length(px.uv - float2(0.35, 0.3)) * 1.6)), saturate(far));
}
