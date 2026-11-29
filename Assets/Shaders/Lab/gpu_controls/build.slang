// A button, a switch, a slider and a wheel-scrolled list that live wholly on the GPU: their state is a list, a pass
// answers the input and shade draws them, the words shaped by the host. Only the `ui` library: no shapes, no C#.
// Laid out in screen pixels, so open it over the window:
// dotnet run --project Tools/Shaders -- --post=Lab/gpu_controls
import ui;

struct Controls
{
    uint clicks;
    uint on;
    uint grabbed;       // the slider has the press
    float value;
    float slide;        // the switch's knob, easing to `on`
    float scrolled;     // pixels
    float scrolling;    // where the scroll is easing to
};

[Size(1)] List<Controls> controls;

[Words("Settings — Wavy fjords", 34, bold)] List<Glyph> title;
[Words("Clicks", 32)] List<Glyph> clicksWord;
[Words("Row", 24)] List<Glyph> rowWord;
// Figures to put numbers together from: one font size each.
[Words("0123456789", 32)] List<Glyph> figures;
[Words("0123456789", 24)] List<Glyph> smallFigures;

static const Rect Panel = Rect(60, 60, 460, 640);
static const Rect Button = Rect(90, 90, 430, 150);
static const Rect Switch = Rect(90, 180, 190, 230);
static const Rect Slider = Rect(90, 260, 430, 300);
static const Rect Scroll = Rect(90, 330, 430, 570);
static const float Row = 44;
static const uint Rows = 20;

static const float4 Blue = float4(0.22, 0.45, 0.85, 1);
static const float4 Track = float4(0.25, 0.27, 0.32, 1);
static const float4 White = float4(1, 1, 1, 1);

[Pass(1, groups: 1)]
void think(uint i)
{
    Controls c = controls[0];
    bool down = cursor.pressed(buttons.left);

    // A click is a press and a release on the same control.
    if (cursor.released(buttons.left) && cursor.over(Button) && cursor.pressedOn(Button))
        c.clicks += 1;
    if (down && cursor.pressedOn(Switch))
        c.on ^= 1;
    c.slide += (float(c.on) - c.slide) * (1 - exp(-dt * 18));

    // Grabbed, the slider follows the pointer wherever it goes.
    if (down && cursor.pressedOn(Slider))
        c.grabbed = 1;
    if (c.grabbed != 0)
        c.value = saturate(Slider.fraction(cursor.at).x);
    if (!cursor.held(buttons.left))
        c.grabbed = 0;

    if (cursor.over(Scroll))
        c.scrolling -= cursor.wheel * Row;
    c.scrolling = clamp(c.scrolling, 0, Rows * Row - Scroll.size.y);
    c.scrolled += (c.scrolling - c.scrolled) * (1 - exp(-dt * 20));

    controls[0] = c;
}

/// `r`, rounded, painted where `p` is in it.
void fill(inout float4 c, float2 p, Rect r, float radius, float4 tint)
{
    c = lerp(c, tint, r.coverage(p, radius) * tint.a);
}

/// The figure for `digit`, with its left edge at `left`; its advance comes back.
float figure(inout float4 c, float2 p, Glyph g, float2 left)
{
    // A figure's own place in "0123456789" is taken off: they are all the same width.
    float advance = g.run.x / 10;
    float2 inside = p - left - float2(fmod(g.at.x, advance), g.at.y);
    if (all(inside >= 0) && all(inside < g.size))
        c = lerp(c, White, glyphs.coverage(g, inside));
    return advance;
}

float4 panel(ItemInput i)
{
    float2 p = i.pixel;
    if (!Panel.holds(p))
        discard;
    Controls state = controls[0];
    float4 c = float4(0.08, 0.09, 0.12, 1);

    bool held = cursor.held(buttons.left) && cursor.pressedOn(Button);
    fill(c, p, Button, 10, !cursor.over(Button) ? Blue : held ? float4(0.16, 0.36, 0.72, 1) : float4(0.30, 0.55, 0.95, 1));
    float2 number = float2(Button.centre.x + clicksWord[0].run.x * 0.5, Button.centre.y - clicksWord[0].run.y * 0.5);
    for (uint place = state.clicks >= 100 ? 100 : state.clicks >= 10 ? 10 : 1; place > 0; place /= 10)
        number.x += figure(c, p, figures[state.clicks / place % 10], number);

    fill(c, p, Switch, 25, lerp(Track, Blue, state.slide));
    float2 knob = float2(lerp(Switch.topLeft.x + 25, Switch.bottomRight.x - 25, state.slide), Switch.centre.y);
    fill(c, p, Rect(knob - 20, knob + 20), 20, White);

    Rect track = Rect(Slider.topLeft.x, Slider.centre.y - 5, Slider.bottomRight.x, Slider.centre.y + 5);
    float at = lerp(track.topLeft.x, track.bottomRight.x, state.value);
    fill(c, p, track, 5, Track);
    fill(c, p, Rect(track.topLeft, float2(at, track.bottomRight.y)), 5, Blue);
    fill(c, p, Rect(float2(at - 12, Slider.centre.y - 12), float2(at + 12, Slider.centre.y + 12)), 12, White);

    if (Scroll.holds(p))
    {
        // Only the row under this pixel is worked out, however many there are.
        uint row = uint((p.y - Scroll.topLeft.y + state.scrolled) / Row);
        float top = Scroll.topLeft.y + row * Row - state.scrolled;
        Rect line = Rect(Scroll.topLeft.x, top + 2, Scroll.bottomRight.x, top + Row - 2);
        bool under = cursor.over(Scroll) && line.holds(cursor.at);
        fill(c, p, line, 6, under ? float4(0.24, 0.28, 0.38, 1) : float4(0.14, 0.16, 0.21, 1));
        float2 after = float2(line.centre.x + rowWord[0].run.x * 0.5, line.centre.y - rowWord[0].run.y * 0.5);
        for (uint place = row + 1 >= 10 ? 10 : 1; place > 0; place /= 10)
            after.x += figure(c, p, smallFigures[(row + 1) / place % 10], after);
    }

    return c;
}

[Draw(shade: panel)]
ItemVertex whole(ItemVertex v) => v;

[Draw(shade: ink, copies: 64)]
ItemVertex heading(ItemVertex v)
{
    Glyph g = title[glyphs.at(copy, title[0])];
    return glyphs.quad(v, g, copy, float2(Panel.topLeft.x + 30, Panel.bottomRight.y - 58));
}

float4 ink(ItemInput i) => float4(1, 1, 1, glyphs.coverage(title[glyphs.at(copy, title[0])], i.local));

[Draw(shade: wordInk, copies: 16)]
ItemVertex buttonWord(ItemVertex v)
{
    Glyph g = clicksWord[glyphs.at(copy, clicksWord[0])];
    return glyphs.quad(v, g, copy, Button.centre - g.run * 0.5 - float2(24, 0));
}

float4 wordInk(ItemInput i) => float4(1, 1, 1, glyphs.coverage(clicksWord[glyphs.at(copy, clicksWord[0])], i.local));

[Draw(shade: rowInk, copies: 3 * 8)]
ItemVertex rowWords(ItemVertex v)
{
    // Three letters of "Row" for each row that can show.
    float scrolled = controls[0].scrolled;
    uint row = uint(scrolled / Row) + copy / 3;
    Glyph g = rowWord[copy % 3];
    float2 middle = float2(Scroll.centre.x - 14, Scroll.topLeft.y + (row + 0.5) * Row - scrolled);
    v = glyphs.quad(v, g, copy % 3, middle - g.run * 0.5);
    if (row >= Rows)
        v.position = float2(-16);
    return v;
}

float4 rowInk(ItemInput i)
{
    if (!Scroll.holds(i.pixel))
        discard;
    return float4(1, 1, 1, glyphs.coverage(rowWord[copy % 3], i.local));
}

void graph()
{
    think();
    whole(frame);
    heading(frame);
    buttonWord(frame);
    rowWords(frame);
}
