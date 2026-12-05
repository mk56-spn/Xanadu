import xanadu;
import rhythm;

const float SIZE = 18;      // the brush's radius, pixels
const float LINGER = 0.5;   // how much of the paint is left after a second
const float RISE = 60;      // pixels a second the paint floats upwards

// shown is what we draw this frame. before is what shown held last frame.
image float4 shown;
[History(shown)] image float4 before;

system draw each pixel px in shown
    reads before
{
    // In the editor the pointer stands in for the player: this is where it is,
    // in pixels from the middle.
    float brush = Circle(SIZE).moved(player.position).filled(px.centred, SIZE);

    // Read from a little below, so the paint rises. The sway makes it smoky.
    float2 here = float2(px.at) + 0.5;
    float sway = sin(px.centred.y * 0.04 + time * 3) * 30;
    float3 old = filtered(before, here + float2(sway, RISE) * dt, px.size).rgb * pow(LINGER, dt);

    px.value = float4(lerp(old, colours.hue(frac(time * 0.15)).rgb, brush), 1);
}

present(shown);
