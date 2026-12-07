// Step 1: A screen and a box on it.
// [Screen(960, 540)] gives the shader its own 16:9 units on the item, scaled cleanly to whatever size the view shows.
import ui;

const Rect Card = Rect(240, 110, 720, 430);

[Screen(960, 540)] inbox Screen view;

[Default(18)] uniform float radius;

const uint Backdrop = 0, CardBox = 1;

system panel each k < 2
{
    ItemVertex corner(uint n)
    {
        Screen s = view[0];
        Rect r = k == Backdrop ? Rect(float2(0), s.size) : Card;
        return s.quad(item.corner(n), r);
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge look(i) into frame;
    }
}

float4 look(ItemInput i)
{
    Screen s = view[0];
    if (copy == Backdrop)
        return float4(0.08, 0.09, 0.12, 1);

    float outer = s.box(i.local, Card.size, radius);
    float inner = s.box(i.local - 2, Card.size - 4, max(radius - 2, 0));
    float3 body = float3(0.14, 0.16, 0.21);
    float3 rim = float3(0.28, 0.32, 0.42);
    return float4(lerp(rim, body, inner), outer);
}
