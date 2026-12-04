import xanadu;
import ui;

static const float RADIUS = 30;    // the marble's size, pixels
static const float PUSH = 900;     // how hard the keys push, pixels a second, every second
static const float GRIP = 0.35;    // how much speed is left after a second of rolling free
static const float GRAVITY = 1800; // pixels a second, every second, downwards
static const float JUMP = 650;     // how fast Space throws it up

// The course: each pad's top middle (x, top, z) and how wide (x) and deep (z) it is. Up is -y.
static const int PADS = 5;
static const float3 PAD_AT[PADS] = { float3(0, 0, 0), float3(0, 0, 450), float3(0, 0, 900), float3(420, -80, 1000), float3(0, 0, 1620) };
static const float2 PAD_SIZE[PADS] = { float2(500, 500), float2(120, 400), float2(600, 500), float2(260, 260), float2(500, 400) };

struct Marble
{
    float3 at;
    float3 velocity;
    float3 across, down, ahead;    // which way its own x, y and z point: how far it has turned
    uint started;
    uint grounded;
};
Stored<Marble> marble;

static const uint PARTS = 64;
static const uint OBJECTS = 33;
[Size(PARTS)] List<scene.Part> parts;
[Size(OBJECTS)] List<scene.Object> objects;
Image<float4> shown;

// Back to the start pad: the first frame, after a fall, or when you press R.
void start()
{
    marble.at = float3(0, -RADIUS, 0);
    marble.velocity = 0;
    marble.across = float3(1, 0, 0);
    marble.down = float3(0, 1, 0);
    marble.ahead = float3(0, 0, 1);
    marble.started = 1;
}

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

// v turned round the unit axis k by angle a (Rodrigues' formula).
float3 turned(float3 v, float3 k, float a) => v * cos(a) + cross(k, v) * sin(a) + k * dot(k, v) * (1 - cos(a));

// Lands the marble on pad k, or bumps it off the pad's side.
void touch(int k, float wasBottom)
{
    float top = PAD_AT[k].y;
    float2 half = PAD_SIZE[k] * 0.5;
    float2 off = marble.at.xz - PAD_AT[k].xz;
    float bottom = marble.at.y + RADIUS;
    if (all(abs(off) <= half) && bottom >= top && wasBottom <= top + 1)
    {
        marble.at.y = top - RADIUS;
        marble.velocity.y = 0;
        marble.grounded = 1;
    }
    else if (bottom > top + 1 && marble.at.y - RADIUS < 40 && all(abs(off) < half + RADIUS))
    {
        float2 inside = half + RADIUS - abs(off);
        if (inside.x < inside.y)
        {
            marble.at.x = PAD_AT[k].x + sign(off.x) * (half.x + RADIUS);
            marble.velocity.x *= -0.3;
        }
        else
        {
            marble.at.z = PAD_AT[k].z + sign(off.y) * (half.y + RADIUS);
            marble.velocity.z *= -0.3;
        }
    }
}

// One thread moves the marble on by one frame.
[Pass(1, over: 1)]
void move(uint i)
{
    if (marble.started == 0 || keyboard.pressed(KeyCode.R))
        start();
    float step = min(dt, 1.0 / 30);

    float2 push = steer() * PUSH * step;
    marble.velocity.xz = (marble.velocity.xz + push) * pow(GRIP, step);
    marble.velocity.y += GRAVITY * step;
    if (marble.grounded != 0 && keyboard.pressed(KeyCode.Space))
        marble.velocity.y = -JUMP;

    float wasBottom = marble.at.y + RADIUS;
    marble.at += marble.velocity * step;
    marble.grounded = 0;
    for (int k = 0; k < PADS; k++)
        touch(k, wasBottom);
    if (marble.at.y > 1200)
        start();

    // Rolling: spin about the line across the way it goes, as far as it went over its radius.
    float speed = length(marble.velocity.xz);
    if (speed > 0.01)
    {
        float3 axis = normalize(cross(float3(0, -1, 0), marble.velocity));
        float a = speed * step / RADIUS;
        marble.across = normalize(turned(marble.across, axis, a));
        marble.down = normalize(turned(marble.down, axis, a));
        // Tiny rounding errors pile up over thousands of frames: keep the axes square.
        marble.down = normalize(marble.down - marble.across * dot(marble.across, marble.down));
        marble.ahead = cross(marble.across, marble.down);
    }
}

// Everything is written down around the marble, so the camera, which looks at the middle, follows it.
[Pass(1, over: 1)]
void record(uint i)
{
    Scene s = Scene(parts, PARTS, objects, OBJECTS);
    float3 eye = marble.at;
    for (int k = 0; k < PADS; k++)
    {
        float deep = 40 - PAD_AT[k].y;
        float3 middle = float3(PAD_AT[k].x, PAD_AT[k].y + deep * 0.5, PAD_AT[k].z);
        s.add(Block(float3(PAD_SIZE[k].x, deep, PAD_SIZE[k].y), 6).moved(middle - eye), Material(colours.slateGray, 10));
    }

    // The marble, with a white spot on each end of its three axes, so you can see it turn.
    s.add(Orb(RADIUS).moved(marble.at - eye), Material(colours.dodgerBlue, 90));
    float3 axes[3] = { marble.across, marble.down, marble.ahead };
    for (int a = 0; a < 3; a++)
        for (int side = -1; side <= 1; side += 2)
            s.melt(Orb(RADIUS * 0.3).moved(marble.at - eye + axes[a] * side * RADIUS * 0.78), Material(colours.white, 90), 2);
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
