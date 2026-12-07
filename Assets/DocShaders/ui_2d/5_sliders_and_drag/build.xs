// Step 5: Sliders, dragging and toggles.
// `s.grabbed(track)` latches which slider is held; `track.fraction(s.at).x` gives 0..1 across it as the pointer drags.
import ui;
import xanadu.math;
import xanadu.colour;
import xanadu.text;

const Rect Card = Rect(120, 70, 840, 470);
const Rect Tracks[3] = {
    Rect(160, 165, 490, 197),
    Rect(160, 245, 490, 277),
    Rect(160, 325, 490, 357),
};
const Rect ToggleBtn = Rect(160, 392, 244, 426);
const Rect PreviewBox = Rect(545, 145, 795, 395);

struct State
{
    uint started;
    uint dragging;   // 0: none, 1..3: slider index + 1
    float sliders[3];
    uint pulse;
};

resource State state;
[Screen(960, 540)] inbox Screen view;

[Words("Hue", "Chroma", "Roundness", "Pulse", 18, bold)] inbox Glyph labels;
outbox uint status[64];
[Typeset(status, 20, bold)] inbox Glyph statusText;

system think once
{
    Screen s = view[0];
    State st = state;
    if (st.started == 0)
    {
        st.started = 1;
        st.sliders[0] = 0.12;
        st.sliders[1] = 0.78;
        st.sliders[2] = 0.42;
        st.pulse = 1;
    }

    if (st.dragging == 0 && s.pressed)
    {
        for (uint k = 0; k < 3; k++)
            if (s.grabbed(Tracks[k]))
                st.dragging = k + 1;
    }

    if (st.dragging != 0)
    {
        uint k = st.dragging - 1;
        st.sliders[k] = saturate(Tracks[k].fraction(s.at).x);
        if (!s.held)
            st.dragging = 0;
    }

    if (s.clicked(ToggleBtn))
        st.pulse = st.pulse == 0 ? 1 : 0;

    state = st;

    uint at = glyphs.write(status, 0, text("Hue "));
    Text num = Text();
    num.append(uint(round(st.sliders[0] * 360)));
    at = glyphs.write(status, at, num);
    at = glyphs.write(status, at, text("  Round "));
    Text rad = Text();
    rad.append(uint(round(st.sliders[2] * 90)));
    at = glyphs.write(status, at, rad);
    glyphs.write(status, at, text("px"));
}

const uint Backdrop = 0, CardBox = 1, Track0 = 2, ToggleCopy = 5, PreviewCopy = 6;

system panels each k < 7
{
    ItemVertex corner(uint n)
    {
        Screen s = view[0];
        Rect r = k == Backdrop    ? Rect(float2(0), s.size)
               : k == CardBox     ? Card
               : k < ToggleCopy   ? Tracks[k - Track0]
               : k == ToggleCopy  ? ToggleBtn
                                  : PreviewBox;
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
        return float4(lerp(float3(0.26, 0.30, 0.40), float3(0.14, 0.16, 0.21), inner), outer);
    }

    if (copy >= Track0 && copy < ToggleCopy)
    {
        uint idx = copy - Track0;
        Rect tr = Tracks[idx];
        float v = st.sliders[idx];
        float r = tr.size.y * 0.5;
        float track = s.box(i.local, tr.size, r);
        float fillW = max(tr.size.x * v, tr.size.y);
        float fill = s.box(i.local, float2(fillW, tr.size.y), r);
        float knobX = lerp(r, tr.size.x - r, v);
        float knobR = st.dragging == idx + 1 ? r * 0.92 : s.over(tr) ? r * 0.85 : r * 0.74;
        float knob = s.box(i.local - float2(knobX - knobR, r - knobR), float2(knobR * 2), knobR);
        float3 accent = colours.oklch(0.75, 0.06 + st.sliders[1] * 0.22, st.sliders[0]).rgb;
        float3 col = lerp(float3(0.20, 0.23, 0.30), accent * 0.85, fill);
        col = lerp(col, float3(1.0), knob);
        return float4(col, track);
    }

    if (copy == ToggleCopy)
    {
        bool on = st.pulse != 0;
        float r = ToggleBtn.size.y * 0.5;
        float outer = s.box(i.local, ToggleBtn.size, r);
        float knobX = on ? ToggleBtn.size.x - r : r;
        float knob = s.box(i.local - float2(knobX - r * 0.72, r - r * 0.72), float2(r * 1.44), r * 0.72);
        float3 trackCol = on ? float3(0.28, 0.68, 0.48) : float3(0.24, 0.27, 0.34);
        return float4(lerp(trackCol, float3(0.98), knob), outer);
    }

    float roundPx = 6 + st.sliders[2] * 90;
    float pulseScale = st.pulse != 0 ? 1.0 + 0.05 * sin(time * 4) : 1.0;
    float2 boxSz = PreviewBox.size * (0.82 * pulseScale);
    float2 offset = (PreviewBox.size - boxSz) * 0.5;
    float body = s.box(i.local - offset, boxSz, min(roundPx, boxSz.x * 0.5));
    float rim = s.box(i.local - offset + 3, boxSz + 6, min(roundPx + 3, boxSz.x * 0.5 + 3));
    float3 swatch = colours.oklch(0.72, 0.04 + st.sliders[1] * 0.24, st.sliders[0]).rgb;
    float3 frameBg = float3(0.10, 0.12, 0.16);
    float3 col = lerp(frameBg, float3(0.95, 0.85, 0.55), saturate(rim - body) * 0.5);
    col = lerp(col, swatch, body);
    return float4(col, s.box(i.local, PreviewBox.size, 14));
}

const uint MaxGlyphs = 40;

Glyph wordAt(uint which, uint nth)
{
    if (which < 4)
        return glyphs.get(labels, which, nth);
    return glyphs.get(statusText, 0, nth);
}

system words after panels each k < 5 * MaxGlyphs
{
    ItemVertex corner(uint n)
    {
        uint which = k / MaxGlyphs, nth = k % MaxGlyphs;
        Glyph g = wordAt(which, nth);
        float2 at = which < 3 ? float2(162, Tracks[which].topLeft.y - 26)
                  : which == 3 ? float2(ToggleBtn.bottomRight.x + 14, ToggleBtn.centre.y - g.run.y * 0.5)
                               : float2(160, 100);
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
    Glyph g = wordAt(which, nth);
    float4 col = which == 4 ? float4(0.98, 0.84, 0.40, 1) : float4(0.88, 0.91, 0.96, 1);
    return float4(col.rgb, col.a * view[0].ink(g, i.local));
}
