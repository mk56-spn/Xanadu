// Step 3: Words on the buttons.
// [Words(...)] asks the host to shape fixed strings into `inbox Glyph` boxes, then glyphs.get + view.glyph + view.ink draw them.
import ui;
import xanadu.math;

const Rect Card = Rect(210, 105, 750, 435);
const Rect ClickBtn = Rect(265, 200, 495, 266);
const Rect ResetBtn = Rect(525, 200, 695, 266);
const uint Pips = 8;

struct State
{
    uint clicks;
    float flash;
};

resource State state;
[Screen(960, 540)] inbox Screen view;
[Words("CLICK ME", "RESET", 22, bold)] inbox Glyph labels;

system update once
{
    State st = state;
    st.flash = max(st.flash - dt * 2.5, 0);
    if (view.clicked(ClickBtn))
    {
        st.clicks += 1;
        st.flash = 1;
    }
    if (view.clicked(ResetBtn))
    {
        st.clicks = 0;
        st.flash = 0.5;
    }
    state = st;
}

const uint Backdrop = 0, CardBox = 1, BtnClick = 2, BtnReset = 3;

system panels each k < 4 + Pips
{
    ItemVertex corner(uint n)
    {
        if (k == Backdrop)
            return view.quad(item.corner(n), view.rect);
        if (k == CardBox)
            return view.quad(item.corner(n), Card);
        if (k == BtnClick)
            return view.quad(item.corner(n), ClickBtn);
        if (k == BtnReset)
            return view.quad(item.corner(n), ResetBtn);
        uint p = k - 4;
        float2 centre = float2(340 + p * 40, 355);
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

        if (k == BtnClick)
        {
            bool hovered = view.over(ClickBtn);
            bool down = view.held && ClickBtn.holds(view.pressedAt) && hovered;
            float3 fill = down ? float3(0.75, 0.56, 0.14) : hovered ? float3(0.98, 0.80, 0.34) : float3(0.90, 0.68, 0.20);
            merge float4(fill, view.box(i.local, ClickBtn.size, 12)) into frame;
        }

        if (k == BtnReset)
        {
            bool hovered = view.over(ResetBtn);
            bool down = view.held && ResetBtn.holds(view.pressedAt) && hovered;
            float3 fill = down ? float3(0.18, 0.21, 0.28) : hovered ? float3(0.27, 0.31, 0.41) : float3(0.21, 0.24, 0.32);
            float outer = view.box(i.local, ResetBtn.size, 12);
            float inner = view.box(i.local - 2, ResetBtn.size - 4, 10);
            merge float4(lerp(float3(0.40, 0.45, 0.58), fill, inner), outer) into frame;
        }

        uint pip = k - 4;
        bool lit = pip < (st.clicks % (Pips + 1));
        float3 pipCol = lit ? float3(0.96, 0.78, 0.28) : float3(0.22, 0.25, 0.32);
        merge float4(pipCol, view.box(i.local, float2(24), 12)) into frame;
    }
}

const uint MaxGlyphs = 16;

system words after panels each k < 2 * MaxGlyphs
{
    ItemVertex corner(uint n)
    {
        uint which = k / MaxGlyphs, nth = k % MaxGlyphs;
        Glyph g = glyphs.get(labels, which, nth);
        Rect btn = which == 0 ? ClickBtn : ResetBtn;
        return view.glyph(item.corner(n), g, nth, btn.centre - g.run * 0.5);
    }
    raster quad of corner

    each fragment i
    {
        uint which = k / MaxGlyphs, nth = k % MaxGlyphs;
        Glyph g = glyphs.get(labels, which, nth);
        float3 inkCol = which == 0 ? float3(0.09, 0.08, 0.05) : float3(0.92, 0.94, 0.98);
        merge float4(inkCol, view.ink(g, i.local)) into frame;
    }
}
