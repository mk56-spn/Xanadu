// Step 2: Hovering and clicking.
// Screen tracks the pointer in your own units: over(), pressed, held, and clicked().
// A resource keeps state from frame to frame, and a `once` system updates it before the draw runs.
import ui;
import xanadu.math;

const Rect Card = Rect(240, 100, 720, 440);
const Rect Button = Rect(350, 195, 610, 265);
const uint Pips = 8;

struct State
{
    uint clicks;
    float flash;
};

resource State state;
[Screen(960, 540)] inbox Screen view;

system update once
{
    State st = state;
    st.flash = max(st.flash - dt * 2.5, 0);
    if (view.clicked(Button))
    {
        st.clicks += 1;
        st.flash = 1;
    }
    state = st;
}

const uint Backdrop = 0, CardBox = 1, ActionBtn = 2;

system panels each k < 3 + Pips
{
    ItemVertex corner(uint n)
    {
        if (k == Backdrop)
            return view.quad(item.corner(n), view.rect);
        if (k == CardBox)
            return view.quad(item.corner(n), Card);
        if (k == ActionBtn)
            return view.quad(item.corner(n), Button);
        uint p = k - 3;
        float2 centre = float2(340 + p * 40, 345);
        return view.quad(item.corner(n), Rect(centre - 12, centre + 12));
    }
    raster quad of corner

    each fragment i
    {
        State st = state;
        if (k == Backdrop)
            merge float4(0.08, 0.09, 0.12, 1) into frame;

        if (k == CardBox)
        {
            float outer = view.box(i.local, Card.size, 18);
            float inner = view.box(i.local - 2, Card.size - 4, 16);
            float3 rim = lerp(float3(0.26, 0.30, 0.40), float3(0.95, 0.76, 0.30), st.flash);
            merge float4(lerp(rim, float3(0.14, 0.16, 0.21), inner), outer) into frame;
        }

        if (k == ActionBtn)
        {
            bool hovered = view.over(Button);
            bool pressed = view.held && Button.holds(view.pressedAt) && hovered;
            float3 fill = pressed ? float3(0.75, 0.56, 0.14)
                        : hovered ? float3(0.98, 0.80, 0.34)
                                  : float3(0.90, 0.68, 0.20);
            fill = lerp(fill, float3(1.0, 0.96, 0.80), st.flash * 0.5);
            float outer = view.box(i.local, Button.size, 12);
            float inner = view.box(i.local - 2, Button.size - 4, 10);
            merge float4(lerp(float3(1.0, 0.90, 0.60), fill, inner), outer) into frame;
        }

        uint pip = k - 3;
        bool lit = pip < (st.clicks % (Pips + 1));
        float3 pipCol = lit ? float3(0.96, 0.78, 0.28) : float3(0.22, 0.25, 0.32);
        merge float4(pipCol, view.box(i.local, float2(24), 12)) into frame;
    }
}
