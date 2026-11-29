import xanadu;

static const float SIZE = 14;      // the dot's radius, pixels

// shown is what we draw this frame. before is what shown held last frame.
Image<float4> shown;
[History(shown)] Image<float4> before;

// Where the dot is at time t, in pixels from the middle.
float2 dotAt(float t) { return float2(cos(t * 1.7) * 200, sin(t * 2.3) * 110); }

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    // How much of this pixel the dot covers right now, 0 to 1.
    float head = Circle(SIZE).moved(dotAt(time)).filled(canvas.centred);

    // Start from what was here last frame, and lay the dot over it.
    float3 old = before[group.pixel].rgb;
    shown[group.pixel] = float4(lerp(old, colours.cyan.rgb, head), 1);
}

void graph()
{
    draw();
    present(shown);
}
