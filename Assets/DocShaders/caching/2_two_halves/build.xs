import xanadu;

const int CURVES = 60;      // more curves, more work

image float4 far;      // the distance at each pixel (only .r is used)
image float4 shown;    // the finished picture

// The distance from p to the nearest of CURVES Bezier curves, each cut into 32 straight
// pieces. That is nearly two thousand little distances for every single pixel.
float tangle(float2 p)
{
    float nearest = 10000;
    for (int k = 0; k < CURVES; k++)
    {
        float2 a = (random2(float2(k, 1)) - 0.5) * float2(430, 230);
        float2 b = (random2(float2(k, 2)) - 0.5) * float2(430, 230);
        float2 c = (random2(float2(k, 3)) - 0.5) * float2(430, 230);
        float2 d = (random2(float2(k, 4)) - 0.5) * float2(430, 230);
        nearest = min(nearest, BezierLine(Bezier(a, b, c, d), 0, 32).distance(p));
    }
    return nearest;
}

// Colouring from a distance: a bright core and a soft glow. This part is cheap.
float3 look(float d)
{
    float core = saturate(2 - d);
    float glow = exp(-d * 0.15);
    return colours.midnightBlue.rgb * 0.5 + colours.cyan.rgb * glow * 0.6 + core;
}

system measure each pixel px in far
{
    px.value = float4(tangle(px.centred), 0, 0, 0);
}

system light each pixel px in shown
    reads far
{
    px.value = float4(look(far[px.at].r), 1);
}

present(shown);
