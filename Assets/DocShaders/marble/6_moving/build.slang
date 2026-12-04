import xanadu;
import ui;

static const float RADIUS = 30;    // the marble's size, pixels
static const float PUSH = 900;     // how hard the keys push, pixels a second, every second
static const float GRIP = 0.35;    // how much speed is left after a second of rolling free
static const float GRAVITY = 1800; // pixels a second, every second, downwards
static const float JUMP = 650;     // how fast Space throws it up

// The course: each pad's top middle (x, top, z) and how wide (x) and deep (z) it is. Up is -y.
static const int PADS = 6;
static const float3 PAD_AT[PADS] = { float3(0, 0, 0), float3(0, 0, 450), float3(0, 0, 900), float3(420, -80, 1000), float3(0, 0, 1350), float3(0, 0, 1750) };
static const float2 PAD_SIZE[PADS] = { float2(500, 500), float2(120, 400), float2(600, 500), float2(260, 260), float2(200, 200), float2(500, 400) };

// Pad 4 slides from side to side: SWING pixels each way, SWAY times a second.
static const int MOVER = 4;
static const float SWING = 250;
static const float SWAY = 0.2;

// Where pad k is now, and how fast it is going. The physics and the picture both ask here, so they always agree.
float3 padAt(int k) => PAD_AT[k] + (k == MOVER ? float3(sin(time * SWAY * TAU) * SWING, 0, 0) : float3(0));
float3 padVelocity(int k) => k == MOVER ? float3(cos(time * SWAY * TAU) * SWING * SWAY * TAU, 0, 0) : 0;

// The gems, and the finish pad you reach once you hold them all.
static const int GEMS = 3;
static const float3 GEM_AT[GEMS] = { float3(0, -40, 450), float3(-220, -40, 980), float3(420, -120, 1000) };
static const float3 FINISH = float3(0, 0, 1830);

struct Marble
{
    float3 at;
    float3 velocity;
    float3 across, down, ahead;    // which way its own x, y and z point: how far it has turned
    uint started;
    uint grounded;
    uint gems;                     // one bit for each gem picked up
    uint won;
    float clock;                   // seconds since the start, stopped at the finish
};
Stored<Marble> marble;

static const uint PARTS = 64;
static const uint OBJECTS = 33;
[Size(PARTS)] List<scene.Part> parts;
[Size(OBJECTS)] List<scene.Object> objects;
Image<float4> shown;

// Back to the start pad. A fall keeps the gems and the clock; the first frame and R start them again too.
void start(bool fresh)
{
    marble.at = float3(0, -RADIUS, 0);
    marble.velocity = 0;
    marble.started = 1;
    if (!fresh)
        return;
    marble.across = float3(1, 0, 0);
    marble.down = float3(0, 1, 0);
    marble.ahead = float3(0, 0, 1);
    marble.gems = 0;
    marble.won = 0;
    marble.clock = 0;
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
void touch(int k, float wasBottom, float step)
{
    float3 pad = padAt(k);
    float top = pad.y;
    float2 half = PAD_SIZE[k] * 0.5;
    float2 off = marble.at.xz - pad.xz;
    float bottom = marble.at.y + RADIUS;
    if (all(abs(off) <= half) && bottom >= top && wasBottom <= top + 1)
    {
        marble.at.y = top - RADIUS;
        marble.velocity.y = 0;
        marble.grounded = 1;
        // Whatever it stands on carries it along.
        marble.at += padVelocity(k) * step;
    }
    else if (bottom > top + 1 && marble.at.y - RADIUS < 40 && all(abs(off) < half + RADIUS))
    {
        float2 inside = half + RADIUS - abs(off);
        if (inside.x < inside.y)
        {
            marble.at.x = pad.x + sign(off.x) * (half.x + RADIUS);
            marble.velocity.x *= -0.3;
        }
        else
        {
            marble.at.z = pad.z + sign(off.y) * (half.y + RADIUS);
            marble.velocity.z *= -0.3;
        }
    }
}

// One thread moves the marble on by one frame.
[Pass(1, over: 1)]
void move(uint i)
{
    if (marble.started == 0 || keyboard.pressed(KeyCode.R))
        start(true);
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
        touch(k, wasBottom, step);
    if (marble.at.y > 1200)
        start(false);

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

    for (int g = 0; g < GEMS; g++)
        if (distance(marble.at, GEM_AT[g]) < RADIUS + 24)
            marble.gems |= 1u << g;
    bool all = marble.gems == (1u << GEMS) - 1;
    if (all && marble.grounded != 0 && length(marble.at.xz - FINISH.xz) < 70)
        marble.won = 1;
    if (marble.won == 0)
        marble.clock += step;
}

// Everything is written down around the marble, so the camera, which looks at the middle, follows it.
[Pass(1, over: 1)]
void record(uint i)
{
    Scene s = Scene(parts, PARTS, objects, OBJECTS);
    float3 eye = marble.at;
    for (int k = 0; k < PADS; k++)
    {
        float3 pad = padAt(k);
        float deep = 40 - pad.y;
        float3 middle = float3(pad.x, pad.y + deep * 0.5, pad.z);
        s.add(Block(float3(PAD_SIZE[k].x, deep, PAD_SIZE[k].y), 6).moved(middle - eye),
            Material(k == MOVER ? colours.steelBlue : colours.slateGray, 10));
    }

    // The marble, with a white spot on each end of its three axes, so you can see it turn.
    s.add(Orb(RADIUS).moved(marble.at - eye), Material(colours.dodgerBlue, 90));
    float3 axes[3] = { marble.across, marble.down, marble.ahead };
    for (int a = 0; a < 3; a++)
        for (int side = -1; side <= 1; side += 2)
            s.melt(Orb(RADIUS * 0.3).moved(marble.at - eye + axes[a] * side * RADIUS * 0.78), Material(colours.white, 90), 2);

    for (int g = 0; g < GEMS; g++)
        if ((marble.gems & (1u << g)) == 0)
            s.add(Block(20, 3).turned(float3(0.62, time * 2 + g, 0.78)).moved(GEM_AT[g] + float3(0, sin(time * 3 + g) * 6, 0) - eye),
                Material(colours.gold, 80, 0.6));

    bool open = marble.gems == (1u << GEMS) - 1;
    s.add(Pillar(70, 6).moved(FINISH - eye), Material(open ? colours.lime : colours.dimGray, 40, open ? 1.0 + 0.5 * sin(time * 6) : 0));
    s.finish();
}

[Pixels]
void look(ItemInput i, Canvas canvas)
{
    Lighting light = Lighting();
    light.background = colours.midnightBlue;
    float depth = 0;
    colour c = scene.shot(parts, objects, Camera(800, 1000).orbited(0, 0.45), canvas, light, depth);

    // The clock, top left, and a dot for each gem.
    float2 corner = -canvas.size * 0.5 + float2(110, 60);
    c.paint(Digits(marble.clock, 44).moved(corner).filled(canvas.centred), marble.won != 0 ? colours.gold : colours.white);
    for (int g = 0; g < GEMS; g++)
    {
        let dot = Circle(10).moved(corner + float2(g * 30 - 30, 50));
        c.paint((marble.gems & (1u << g)) != 0 ? dot.filled(canvas.centred) : dot.outlined(canvas.centred, 2), colours.gold);
    }
    shown[group.pixel] = c;
}

void graph()
{
    move();
    record();
    look();
    present(shown);
}
