import xanadu;

static const float SIZE = 14;      // the dot's radius, pixels

static const float LINGER = 0.3;   // how much of the trail is left after a second
static const float TURN = 0.8;     // radians a second the past swirls
static const float GROW = 0.6;     // how fast the past swells outwards

// shown is what we draw this frame. before is what shown held last frame.
Image<float4> shown;
[History(shown)] Image<float4> before;

// Where the dot is at time t, in pixels from the middle.
float2 dotAt(float t) { return float2(cos(t * 1.7) * 90, sin(t * 2.3) * 60); }

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    float2 at = canvas.centred;
    float head = Circle(SIZE).moved(dotAt(time)).filled(at);

    // Read the past from slightly turned and slightly nearer the middle,
    // so everything old appears to rotate and drift outwards.
    float2 was = rotate(at, -TURN * dt) * (1 - GROW * dt);
    float2 here = float2(group.pixel) + 0.5;
    float3 old = filtered(before, here + (was - at), canvas.size).rgb * pow(LINGER, dt);

    shown[group.pixel] = float4(lerp(old, colours.hue(frac(time * 0.1)).rgb, head), 1);
}

void graph()
{
    draw();
    present(shown);
}
