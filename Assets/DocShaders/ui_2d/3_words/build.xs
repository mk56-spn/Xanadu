// Step 3: Words on the buttons.
// [Words(...)] asks the host to shape fixed strings into `inbox Glyph` boxes, then glyphs.get + s.glyph + s.ink draw them.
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

system think once
{
    Screen s = view[0];
    State st = state;
    st.flash = max(st.flash - dt * 2.5, 0);
    if (s.clicked(ClickBtn))
    {
        st.clicks += 1;
        st.flash = 1;
    }
    if (s.clicked(ResetBtn))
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
        Screen s = view[0];
        if (k == Backdrop)
            return s.quad(item.corner(n), Rect(float2(0), s.size));
        if (k == CardBox)
            return s.quad(item.corner(n), Card);
        if (k == BtnClick)
            return s.quad(item.corner(n), ClickBtn);
        if (k == BtnReset)
            return s.quad(item.corner(n), ResetBtn);
        uint p = k - 4;
        float2 centre = float2(340 + p * 40, 355);
        return s.quad(item.corner(n), Rect(centre - 12, centre + 12));
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge panelLook(i) into frame;
    }
}

float4 panelLook(ItemInput i)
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

    if (copy == BtnClick)
    {
        bool hovered = s.over(ClickBtn);
        bool down = s.held && ClickBtn.holds(s.pressedAt) && hovered;
        float3 fill = down ? float3(0.75, 0.56, 0.14) : hovered ? float3(0.98, 0.80, 0.34) : float3(0.90, 0.68, 0.20);
        return float4(fill, s.box(i.local, ClickBtn.size, 12));
    }

    if (copy == BtnReset)
    {
        bool hovered = s.over(ResetBtn);
        bool down = s.held && ResetBtn.holds(s.pressedAt) && hovered;
        float3 fill = down ? float3(0.18, 0.21, 0.28) : hovered ? float3(0.27, 0.31, 0.41) : float3(0.21, 0.24, 0.32);
        float outer = s.box(i.local, ResetBtn.size, 12);
        float inner = s.box(i.local - 2, ResetBtn.size - 4, 10);
        return float4(lerp(float3(0.40, 0.45, 0.58), fill, inner), outer);
    }

    uint pip = copy - 4;
    bool lit = pip < (st.clicks % (Pips + 1));
    float3 pipCol = lit ? float3(0.96, 0.78, 0.28) : float3(0.22, 0.25, 0.32);
    return float4(pipCol, s.box(i.local, float2(24), 12));
}

const uint MaxGlyphs = 16;

system words after panels each k < 2 * MaxGlyphs
{
    ItemVertex corner(uint n)
    {
        uint which = k / MaxGlyphs, nth = k % MaxGlyphs;
        Glyph g = glyphs.get(labels, which, nth);
        Rect btn = which == 0 ? ClickBtn : ResetBtn;
        return view[0].glyph(item.corner(n), g, nth, btn.centre - g.run * 0.5);
    }
    raster 4 corners of corner as strip

    each fragment ItemInput i
    {
        merge wordLook(i) into frame;
    }
}

float4 wordLook(ItemInput i)
{
    uint which = copy / MaxGlyphs, nth = copy % MaxGlyphs;
    Glyph g = glyphs.get(labels, which, nth);
    float3 inkCol = which == 0 ? float3(0.09, 0.08, 0.05) : float3(0.92, 0.94, 0.98);
    return float4(inkCol, view[0].ink(g, i.local));
}
