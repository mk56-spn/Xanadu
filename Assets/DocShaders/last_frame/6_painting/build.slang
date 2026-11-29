import xanadu;
import rhythm;

static const float SIZE = 18;      // the brush's radius, pixels
static const float LINGER = 0.5;   // how much of the paint is left after a second
static const float RISE = 60;      // pixels a second the paint floats upwards

// shown is what we draw this frame. before is what shown held last frame.
Image<float4> shown;
[History(shown)] Image<float4> before;

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    // In the editor the pointer stands in for the player: this is where it is,
    // in pixels from the middle.
    float brush = Circle(SIZE).moved(player.position).filled(canvas.centred, SIZE);

    // Read from a little below, so the paint rises. The sway makes it smoky.
    float2 here = float2(group.pixel) + 0.5;
    float sway = sin(canvas.centred.y * 0.04 + time * 3) * 30;
    float3 old = filtered(before, here + float2(sway, RISE) * dt, canvas.size).rgb * pow(LINGER, dt);

    shown[group.pixel] = float4(lerp(old, colours.hue(frac(time * 0.15)).rgb, brush), 1);
}

void graph()
{
    draw();
    present(shown);
}
