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
        Rect r = k == Backdrop ? view.rect : Card;
        return view.quad(item.corner(n), r);
    }
    raster quad of corner

    each fragment i
    {
        if (k == Backdrop)
            merge float4(0.08, 0.09, 0.12, 1) into frame;

        float outer = view.box(i.local, Card.size, radius);
        float inner = view.box(i.local - 2, Card.size - 4, max(radius - 2, 0));
        float3 body = float3(0.14, 0.16, 0.21);
        float3 rim = float3(0.28, 0.32, 0.42);
        merge float4(lerp(rim, body, inner), outer) into frame;
    }
}
