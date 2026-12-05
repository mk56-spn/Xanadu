// Images that outlive the frame. A comet circles the item; `shown` (the trail alone) is drawn
// fresh each frame from `before`, its own last frame (previous), faded a little, so the comet
// leaves a trail. `seen` puts it over the paint, and is what the item shows. On
// the beat it drops a spot of paint into `paint` (kept), which nothing clears: the spots pile up
// for as long as the item is shown, and start over when its size changes.
import xanadu;

image float4 paint kept;
image float4 shown;
image float4 before previous shown;
image float4 seen;

/// How much of last frame's trail is left after a second.
uniform float linger = 0.2;

/// Where the comet is at `t`, in pixels from the item's centre.
float2 comet(float t, float2 size) { return float2(cos(t * 1.7), sin(t * 2.3)) * size * 0.38; }

system fade each pixel px in shown reads before writes paint
{
    float2 at = px.centred;
    float head = sdf.filled(length(at - comet(time, px.size)) - 14, 1.5);
    float4 trail = before[px.at] * pow(linger, dt);
    float4 lit = float4(colours.cyan.rgb, 1) * head;
    px.value = lit + trail * (1 - lit.a);
    // A spot of paint where the comet is on each beat, kept for good.
    float hit = beats.pulse(1.0, 0.08);
    float spot = sdf.filled(length(at - comet(floor(beat) * 0.6, px.size)) - 30, 2) * step(0.5, hit);
    if (spot > 0)
        paint[px.at] = float4(colours.hue(frac(floor(beat) * 0.13)).rgb, 1) * spot + paint[px.at] * (1 - spot);
}

system compose each pixel px in seen reads shown, paint
{
    float4 trail = shown[px.at];
    float4 under = paint[px.at] * 0.6 + float4(colours.midnightBlue.rgb, 1) * (1 - paint[px.at].a * 0.6);
    px.value = trail + under * (1 - trail.a);
}

present(seen);
