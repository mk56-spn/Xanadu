import xanadu;

const float SIZE = 14;      // the dot's radius, pixels

const float LINGER = 0.4;   // how much of the trail is left after a second
const float SPREAD = 1.5;   // how far away the neighbours we mix in are, pixels

// shown is what we draw this frame. before is what shown held last frame.
image float4 shown;
[History(shown)] image float4 before;

// Where the dot is at time t, in pixels from the middle.
float2 dotAt(float t) { return float2(cos(t * 1.7) * 200, sin(t * 2.3) * 110); }

system draw each pixel px in shown
    reads before
{
    float head = Circle(SIZE).moved(dotAt(time)).filled(px.centred);

    // Instead of reading the one pixel that was here, average four round it.
    float2 here = float2(px.at) + 0.5;
    float3 old = (filtered(before, here + float2(SPREAD, 0), px.size).rgb
                + filtered(before, here - float2(SPREAD, 0), px.size).rgb
                + filtered(before, here + float2(0, SPREAD), px.size).rgb
                + filtered(before, here - float2(0, SPREAD), px.size).rgb) / 4;

    px.value = float4(lerp(old * pow(LINGER, dt), colours.cyan.rgb, head), 1);
}

present(shown);
