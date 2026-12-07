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

system think once
{
    Screen s = view[0];
    State st = state;
    st.flash = max(st.flash - dt * 2.5, 0);
    if (s.clicked(Button))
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
        Screen s = view[0];
        if (k == Backdrop)
            return s.quad(item.corner(n), Rect(float2(0), s.size));
        if (k == CardBox)
            return s.quad(item.corner(n), Card);
        if (k == ActionBtn)
            return s.quad(item.corner(n), Button);
        uint p = k - 3;
        float2 centre = float2(340 + p * 40, 345);
        return s.quad(item.corner(n), Rect(centre - 12, centre + 12));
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
    State st = state;
    if (copy == Backdrop)
        return float4(0.08, 0.09, 0.12, 1);

    if (copy == CardBox)
    {
        float outer = s.box(i.local, Card.size, 18);
        float inner = s.box(i.local - 2, Card.size - 4, 16);
        float3 rim = lerp(float3(0.26, 0.30, 0.40), float3(0.95, 0.76, 0.30), st.flash);
        return float4(lerp(rim, float3(0.14, 0.16, 0.21), inner), outer);
    }

    if (copy == ActionBtn)
    {
        bool hovered = s.over(Button);
        bool pressed = s.held && Button.holds(s.pressedAt) && hovered;
        float3 fill = pressed ? float3(0.75, 0.56, 0.14)
                    : hovered ? float3(0.98, 0.80, 0.34)
                              : float3(0.90, 0.68, 0.20);
        fill = lerp(fill, float3(1.0, 0.96, 0.80), st.flash * 0.5);
        float outer = s.box(i.local, Button.size, 12);
        float inner = s.box(i.local - 2, Button.size - 4, 10);
        return float4(lerp(float3(1.0, 0.90, 0.60), fill, inner), outer);
    }

    uint pip = copy - 3;
    bool lit = pip < (st.clicks % (Pips + 1));
    float3 pipCol = lit ? float3(0.96, 0.78, 0.28) : float3(0.22, 0.25, 0.32);
    return float4(pipCol, s.box(i.local, float2(24), 12));
}
