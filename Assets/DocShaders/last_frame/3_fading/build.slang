import xanadu;

static const float SIZE = 14;      // the dot's radius, pixels

static const float LINGER = 0.15;  // how much of the trail is left after a second

// shown is what we draw this frame. before is what shown held last frame.
Image<float4> shown;
[History(shown)] Image<float4> before;

// Where the dot is at time t, in pixels from the middle.
float2 dotAt(float t) { return float2(cos(t * 1.7) * 200, sin(t * 2.3) * 110); }

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    float head = Circle(SIZE).moved(dotAt(time)).filled(canvas.centred);

    // pow(LINGER, dt) fades at the same speed whatever the frame rate.
    float3 old = before[group.pixel].rgb * pow(LINGER, dt);
    shown[group.pixel] = float4(lerp(old, colours.cyan.rgb, head), 1);
}

void graph()
{
    draw();
    present(shown);
}
