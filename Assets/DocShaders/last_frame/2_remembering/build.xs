import xanadu;

const float SIZE = 14;      // the dot's radius, pixels

// shown is what we draw this frame. before is what shown held last frame.
image float4 shown;
[History(shown)] image float4 before;

// Where the dot is at time t, in pixels from the middle.
float2 dotAt(float t) { return float2(cos(t * 1.7) * 200, sin(t * 2.3) * 110); }

system draw each pixel px in shown
    reads before
{
    // How much of this pixel the dot covers right now, 0 to 1.
    float head = Circle(SIZE).moved(dotAt(time)).filled(px.centred);

    // Start from what was here last frame, and lay the dot over it.
    float3 old = before[px.at].rgb;
    px.value = float4(lerp(old, colours.cyan.rgb, head), 1);
}

present(shown);
