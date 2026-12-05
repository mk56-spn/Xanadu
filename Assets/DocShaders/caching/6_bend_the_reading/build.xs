import xanadu;

const int CURVES = 60;      // more curves, more work

[Cached] image float4 far;    // filled once, then kept
image float4 shown;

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

// Everything here is live, and all of it is cheap: it only needs the distance.
float3 look(float d)
{
    float core = saturate(2 - d);
    float glow = exp(-d * (0.1 + 0.1 * sin01(time * 2)));
    float rings = smoothstep(0.85, 1, sin(d * 0.35 - time * 5)) * exp(-d * 0.04);
    return colours.midnightBlue.rgb * 0.5 + colours.cyan.rgb * glow * 0.6
         + colours.hotPink.rgb * rings + core;
}

system measure each pixel px in far
{
    px.value = float4(tangle(px.centred), 0, 0, 0);
}

system light each pixel px in shown
    reads far
{
    // The same wobble, moved here: bend where we READ the cache from.
    float2 here = float2(px.at) + 0.5;
    here.x += sin(px.centred.y * 0.04 + time * 3) * 12;

    // filtered blends between the cached pixels, so the bend stays smooth.
    float d = filtered(far, here, px.size).r;
    px.value = float4(look(d), 1);
}

present(shown);
