// 10,000 dots the GPU keeps from frame to frame. `move` makes each one the first time it sees it
// (the list starts zeroed, so a dot of no size isn't made yet) and then pulls it towards the
// attractor once a frame; `dot` draws each one, a copy of a quad apiece.
import xanadu;

const uint DOTS = 10000;

// Where the dots are pulled to, in pixels from the centre: drag its dot on the preview.
uniform float2 attractor = float2(0, 0);
uniform float pull = 600;

struct Dot
{
    float2 position;    // pixels from the centre
    float2 velocity;    // pixels a second
    float size;         // width in pixels
    float hue;
};

list Dot dots[DOTS];

Dot start(uint i)
{
    Dot d;
    d.position = (random2(float2(i, 1)) - 0.5) * float2(1600, 900);
    d.velocity = float2(0, 0);
    d.size = lerp(3, 8, random(float2(i, 2)));
    d.hue = random(float2(i, 3));
    return d;
}

system move each row k (inout Dot d) in dots
{
    if (d.size == 0)
        d = start(k);
    float2 towards = attractor - d.position;
    d.velocity += normalize(towards + 0.001) * pull * dt;
    // A little drag, so they swirl round the attractor instead of flying off.
    d.velocity *= exp(-dt * 0.8);
    d.position += d.velocity * dt;
}
