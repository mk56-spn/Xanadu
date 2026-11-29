import xanadu;

static const float SIZE = 14;      // the dot's radius, pixels

static const float LINGER = 0.4;   // how much of the trail is left after a second
static const float SPREAD = 1.5;   // how far away the neighbours we mix in are, pixels

// shown is what we draw this frame. before is what shown held last frame.
Image<float4> shown;
[History(shown)] Image<float4> before;

// Where the dot is at time t, in pixels from the middle.
float2 dotAt(float t) { return float2(cos(t * 1.7) * 200, sin(t * 2.3) * 110); }

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    float head = Circle(SIZE).moved(dotAt(time)).filled(canvas.centred);

    // Instead of reading the one pixel that was here, average four round it.
    float2 here = float2(group.pixel) + 0.5;
    float3 old = (filtered(before, here + float2(SPREAD, 0), canvas.size).rgb
                + filtered(before, here - float2(SPREAD, 0), canvas.size).rgb
                + filtered(before, here + float2(0, SPREAD), canvas.size).rgb
                + filtered(before, here - float2(0, SPREAD), canvas.size).rgb) / 4;

    shown[group.pixel] = float4(lerp(old * pow(LINGER, dt), colours.cyan.rgb, head), 1);
}

void graph()
{
    draw();
    present(shown);
}
