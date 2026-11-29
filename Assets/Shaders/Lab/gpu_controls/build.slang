// A button, a switch, a slider and a wheel-scrolled list that live wholly on the GPU: their state is a list, a pass
// answers xanadu.input, and shade draws them; the heading is shaped by the host (xanadu.glyphs). No C# knows they exist. Laid out in screen pixels, so open it over the
// window: dotnet run --project Tools/Shaders -- --post=Lab/gpu_controls
import xanadu;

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

static const Rect Panel = Rect(60, 60, 460, 640);
static const Rect Button = Rect(90, 90, 430, 150);
static const Rect Switch = Rect(90, 180, 190, 230);
static const Rect Slider = Rect(90, 260, 430, 300);
static const Rect Scroll = Rect(90, 330, 430, 570);
static const float Row = 44;
static const uint Rows = 20;

[Pass(1, groups: 1)]
void think(uint i)
{
    Controls c = controls[0];
    bool down = cursor.pressed(buttons.left);

    // A click is a press and a release on the same control.
    if (cursor.released(buttons.left) && cursor.within(Button) && cursor.pressedOn(Button))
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

    if (cursor.within(Scroll))
        c.scrolling -= cursor.wheel * Row;
    c.scrolling = clamp(c.scrolling, 0, Rows * Row - Scroll.size.y);
    c.scrolled += (c.scrolling - c.scrolled) * (1 - exp(-dt * 20));

    controls[0] = c;
}

/// `r` as a rounded box, painted where `p` is in it.
void fill(inout colour c, float2 p, Rect r, float radius, colour tint)
{
    c = lerp(c, tint, Box(r.size, radius).moved(r.centre).filled(p) * tint.a);
}

void label(inout colour c, float2 p, Text words, float2 middle, float height)
{
    c = lerp(c, colours.white, Label(words, height).moved(middle).filled(p));
}

colour held(Rect r) => cursor.within(r) ? (cursor.held(buttons.left) && cursor.pressedOn(r) ? colour(0.16, 0.36, 0.72, 1) : colour(0.30, 0.55, 0.95, 1)) : colour(0.22, 0.45, 0.85, 1);

float4 panel(ItemInput i)
{
    float2 p = i.pixel;
    if (!Rect(Panel.topLeft - 2, Panel.bottomRight + 2).holds(p))
        discard;
    Controls state = controls[0];
    colour c = colour(0.08, 0.09, 0.12, 1);

    fill(c, p, Button, 10, held(Button));
    Text clicked = text("CLICKS ");
    clicked.append(state.clicks);
    label(c, p, clicked, Button.centre, 32);

    fill(c, p, Switch, 25, lerp(colour(0.25, 0.27, 0.32, 1), colour(0.22, 0.45, 0.85, 1), state.slide));
    float2 knob = float2(lerp(Switch.topLeft.x + 25, Switch.bottomRight.x - 25, state.slide), Switch.centre.y);
    fill(c, p, Rect(knob - 20, knob + 20), 20, colours.white);

    Rect track = Rect(Slider.topLeft.x, Slider.centre.y - 5, Slider.bottomRight.x, Slider.centre.y + 5);
    float at = lerp(track.topLeft.x, track.bottomRight.x, state.value);
    fill(c, p, track, 5, colour(0.25, 0.27, 0.32, 1));
    fill(c, p, Rect(track.topLeft, float2(at, track.bottomRight.y)), 5, colour(0.30, 0.55, 0.95, 1));
    fill(c, p, Rect(float2(at - 12, Slider.centre.y - 12), float2(at + 12, Slider.centre.y + 12)), 12, colours.white);

    if (Scroll.holds(p))
    {
        // Only the row under this pixel is worked out, however many there are.
        float y = p.y - Scroll.topLeft.y + state.scrolled;
        uint row = uint(y / Row);
        float top = Scroll.topLeft.y + row * Row - state.scrolled;
        Rect line = Rect(Scroll.topLeft.x, top + 2, Scroll.bottomRight.x, top + Row - 2);
        bool under = cursor.within(Scroll) && line.holds(cursor.at);
        fill(c, p, line, 6, under ? colour(0.24, 0.28, 0.38, 1) : colour(0.14, 0.16, 0.21, 1));
        Text name = text("ROW ");
        name.append(row + 1);
        label(c, p, name, line.centre, 24);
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

void graph()
{
    think();
    whole(frame);
    heading(frame);
}
