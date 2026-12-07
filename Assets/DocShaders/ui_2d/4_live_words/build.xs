// Step 4: Live text from the GPU, and keys too.
// An outbox uint buffer holds character codes the GPU writes with glyphs.write; [Typeset(...)] shapes them cleanly.
import ui;
import xanadu.math;
import xanadu.text;

const Rect Card = Rect(210, 95, 750, 445);
const Rect ClickBtn = Rect(265, 225, 495, 291);
const Rect ResetBtn = Rect(525, 225, 695, 291);

struct State
{
    uint clicks;
    float flash;
};

resource State state;
[Screen(960, 540)] inbox Screen view;

[Words("CLICK ME", "RESET", 22, bold)] inbox Glyph labels;
[Words("Space to click, R to reset", 16)] inbox Glyph hint;

outbox uint readout[48];
[Typeset(readout, 32, bold)] inbox Glyph readoutText;

system think once
{
    Screen s = view[0];
    State st = state;
    st.flash = max(st.flash - dt * 2.5, 0);

    if (s.clicked(ClickBtn) || keyboard.pressed(KeyCode.Space))
    {
        st.clicks += 1;
        st.flash = 1;
    }
    if (s.clicked(ResetBtn) || keyboard.pressed(KeyCode.R))
    {
        st.clicks = 0;
        st.flash = 0.5;
    }
    state = st;

    uint at = glyphs.write(readout, 0, text("Clicks: "));
    Text countText = Text();
    countText.append(st.clicks);
    glyphs.write(readout, at, countText);
}

const uint Backdrop = 0, CardBox = 1, BtnClick = 2, BtnReset = 3;

system panels each k < 4
{
    ItemVertex corner(uint n)
    {
        Screen s = view[0];
        Rect r = k == Backdrop ? Rect(float2(0), s.size)
               : k == CardBox  ? Card
               : k == BtnClick ? ClickBtn
                               : ResetBtn;
        return s.quad(item.corner(n), r);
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
        bool down = (s.held && ClickBtn.holds(s.pressedAt) && hovered) || keyboard.held(KeyCode.Space);
        float3 fill = down ? float3(0.75, 0.56, 0.14) : hovered ? float3(0.98, 0.80, 0.34) : float3(0.90, 0.68, 0.20);
        return float4(fill, s.box(i.local, ClickBtn.size, 12));
    }

    bool hovered = s.over(ResetBtn);
    bool down = (s.held && ResetBtn.holds(s.pressedAt) && hovered) || keyboard.held(KeyCode.R);
    float3 fill = down ? float3(0.18, 0.21, 0.28) : hovered ? float3(0.27, 0.31, 0.41) : float3(0.21, 0.24, 0.32);
    float outer = s.box(i.local, ResetBtn.size, 12);
    float inner = s.box(i.local - 2, ResetBtn.size - 4, 10);
    return float4(lerp(float3(0.40, 0.45, 0.58), fill, inner), outer);
}

const uint MaxGlyphs = 32;

Glyph pickGlyph(uint which, uint nth)
{
    if (which == 0)
        return glyphs.get(labels, 0, nth);
    if (which == 1)
        return glyphs.get(labels, 1, nth);
    if (which == 2)
        return glyphs.get(readoutText, 0, nth);
    return glyphs.get(hint, 0, nth);
}

system words after panels each k < 4 * MaxGlyphs
{
    ItemVertex corner(uint n)
    {
        uint which = k / MaxGlyphs, nth = k % MaxGlyphs;
        Glyph g = pickGlyph(which, nth);
        float2 at = which == 0 ? ClickBtn.centre - g.run * 0.5
                  : which == 1 ? ResetBtn.centre - g.run * 0.5
                  : which == 2 ? float2(Card.centre.x - g.run.x * 0.5, 145)
                               : float2(Card.centre.x - g.run.x * 0.5, 365);
        return view[0].glyph(item.corner(n), g, nth, at);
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
    Glyph g = pickGlyph(which, nth);
    float4 col = which == 0 ? float4(0.09, 0.08, 0.05, 1)
               : which == 2 ? float4(0.98, 0.84, 0.40, 1)
               : which == 3 ? float4(0.65, 0.70, 0.82, 0.75)
                            : float4(0.92, 0.94, 0.98, 1);
    return float4(col.rgb, col.a * view[0].ink(g, i.local));
}
