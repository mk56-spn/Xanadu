import xanadu;
import ui;

static const float RADIUS = 30;    // the marble's size, pixels
static const float PUSH = 900;     // how hard the keys push, pixels a second, every second
static const float GRIP = 0.35;    // how much speed is left after a second of rolling free

// What the marble has to remember from one frame to the next. Stored starts at zero.
struct Marble
{
    float3 at;
    float3 velocity;
};
Stored<Marble> marble;

static const uint PARTS = 64;
static const uint OBJECTS = 33;
[Size(PARTS)] List<scene.Part> parts;
[Size(OBJECTS)] List<scene.Object> objects;
Image<float4> shown;

// WASD or the arrows, as a direction on the floor: x right, y away from the camera.
float2 steer()
{
    float2 d = 0;
    if (keyboard.held(KeyCode.A) || keyboard.held(KeyCode.Left)) d.x -= 1;
    if (keyboard.held(KeyCode.D) || keyboard.held(KeyCode.Right)) d.x += 1;
    if (keyboard.held(KeyCode.W) || keyboard.held(KeyCode.Up)) d.y += 1;
    if (keyboard.held(KeyCode.S) || keyboard.held(KeyCode.Down)) d.y -= 1;
    return length(d) > 0 ? normalize(d) : d;
}

// One thread moves the marble on by one frame: push, slow down, move.
[Pass(1, over: 1)]
void move(uint i)
{
    float step = min(dt, 1.0 / 30);
    float2 push = steer() * PUSH * step;
    marble.velocity.xz = (marble.velocity.xz + push) * pow(GRIP, step);
    marble.at += marble.velocity * step;
    marble.at.y = -RADIUS;
    marble.at.xz = clamp(marble.at.xz, -1950, 1950);
}

// Everything is written down around the marble, so the camera, which looks at the middle, follows it.
[Pass(1, over: 1)]
void record(uint i)
{
    Scene s = Scene(parts, PARTS, objects, OBJECTS);
    float3 eye = marble.at;
    // One tile, copied 20 more times each way.
    s.add(Block(float3(96, 40, 96), 4).copied(float3(100, 0, 100), float3(20, 0, 20)).moved(float3(0, 20, 0) - eye),
        Material(colours.slateGray, 10));
    s.add(Orb(RADIUS).moved(marble.at - eye), Material(colours.dodgerBlue, 90));
    s.finish();
}

[Pixels]
void look(ItemInput i, Canvas canvas)
{
    Lighting light = Lighting();
    light.background = colours.midnightBlue;
    float depth = 0;
    shown[group.pixel] = scene.shot(parts, objects, Camera(800, 1000).orbited(0, 0.45), canvas, light, depth);
}

void graph()
{
    move();
    record();
    look();
    present(shown);
}
