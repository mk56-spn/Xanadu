module mockups.kit;
using engine.text;
using ui.ui2d as ui;
using ui.icons as icons;
using ui.theme;

// What the mock-ups share: short names for spawning widgets, and the widgets a mock-up needs that only draw. Each
// mock-up sets its own colours, sizes and spacing.

/// Colours beside the theme's: source code by Syntax role, and the timeline's rows by Track.kind.
public singleton Palette { float4 syntax[8]; float4 tracks[8]; }
/// Roles of source code, in the order of Palette.syntax.
public const uint Plain = 0, Keyword = 1, TypeName = 2, Function = 3, Number = 4, Comment = 5, Punctuation = 6;

/// 0xRRGGBB as a colour.
public float4 hex(uint rgb, float alpha = 1) { return float4(float((rgb >> 16) & 255), float((rgb >> 8) & 255), float(rgb & 255), 255 * alpha) / 255; }

/// A column. `padding` is the space at its sides, and at its top and bottom.
public Entity column(Entity parent, float2 size, float2 padding, float gap, uint background = ThemeNone, float radius = 0, float align = ui.Stretch, float justify = 0)
{
    return cmd.SpawnChild(parent, ui.Column, ui.Stack(ui.Vertical, gap, align, justify), ui.Box(size, half2(padding)), ui.Style(background, ThemeText, radius));
}

/// A row, its children centred across it.
public Entity row(Entity parent, float2 size, float2 padding, float gap, uint background = ThemeNone, float radius = 0, float align = 0.5, float justify = 0)
{
    return cmd.SpawnChild(parent, ui.Row, ui.Stack(ui.Horizontal, gap, align, justify), ui.Box(size, half2(padding)), ui.Style(background, ThemeText, radius));
}

/// A page that fills the window.
public Entity page(uint direction, float2 padding, float gap, uint background)
{
    return cmd.Spawn(ui.Widget, ui.Stack(direction, gap, ui.Stretch), ui.Box(float2(0, 0), half2(padding)), ui.Style(background, ThemeText, 0), ui.Grow(1));
}

public void grow(Entity e, float weight = 1) { cmd.Add(e, ui.Grow(weight)); }
public void place(Entity e, float x, float y) { cmd.Add(e, ui.Position(float2(x, y))); }
public void edge(Entity e, uint sides = ui.AllSides, uint colour = ThemeHairline, float width = 1) { cmd.Add(e, ui.Border(colour, sides, width)); }
public void shadow(Entity e, float blur, float drop, float opacity) { cmd.Add(e, ui.Shadow(blur, drop, opacity)); }
/// Takes up the free space of a row or column.
public void space(Entity parent) { cmd.SpawnChild(parent, ui.Widget, ui.Grow(1)); }
/// A gap of a fixed size.
public void gap(Entity parent, float width, float height) { cmd.SpawnChild(parent, ui.Widget, ui.Box(float2(width, height))); }

public Entity words(Entity parent, Characters text, float size, uint colour = ThemeText, uint face = Sans, float tracking = 0)
{
    return cmd.SpawnChild(parent, ui.Label, ui.Style(ThemeNone, colour, 0), makeText(text, size, TextLeft, face, tracking));
}

/// Words in a box of a given width, against one of its sides or in its middle.
public Entity wordsIn(Entity parent, Characters text, float width, uint align, float size, uint colour = ThemeText, uint face = Sans, float tracking = 0)
{
    return cmd.SpawnChild(parent, ui.Label, ui.Style(ThemeNone, colour, 0), ui.Box(float2(width, 0)), makeText(text, size, align, face, tracking));
}

/// Words in the middle of a filled, rounded box.
public Entity button(Entity parent, Characters text, float2 size, float padding, float textSize, uint background, uint colour, float radius, uint face = Sans)
{
    return cmd.SpawnChild(parent, ui.Label, ui.Style(background, colour, radius), ui.Box(size, half2(padding, 0)), makeText(text, textSize, TextCentre, face));
}

/// An icon in the middle of a filled, rounded box.
public Entity iconButton(Entity parent, icons.Shape shape, float2 size, float iconSize, uint background, uint colour, float radius, float stroke = 1.5)
{
    Entity box = row(parent, size, float2(0, 0), 0, background, radius, 0.5, 0.5);
    icons.addIcon(box, shape, iconSize, colour, stroke);
    return box;
}

/// A line across a column (width 0) or down a row (height 0).
public void rule(Entity parent, float width, float height, uint colour = ThemeHairline)
{
    cmd.SpawnChild(parent, ui.Widget, ui.Box(float2(max(width, 1), max(height, 1))), ui.Style(colour, ThemeText, 0));
}

/// A dot, or a rounded bar, of a theme colour.
public void dot(Entity parent, float2 size, uint colour) { cmd.SpawnChild(parent, ui.Widget, ui.Box(size), ui.Style(colour, ThemeText, 0.5 * min(size.x, size.y))); }

/// A small square of one of the timeline's colours.
public component Swatch { uint track; float radius; }
prefab SwatchBox : ui.Widget { ui.CustomDraw; Swatch; }
public void swatch(Entity parent, uint track, float2 size, float radius) { cmd.SpawnChild(parent, SwatchBox, Swatch(track, radius), ui.Box(size)); }

colour SwatchLook(in Swatch s, in ui.Box b, SwatchBox, Pixel px)
{
    float4 c = Palette.tracks[s.track];
    c.a *= ui.boxCoverage(px.local, b.rect.zw, s.radius);
    return c;
}

/// A bar filled up to `value` (0..1), with a knob there when `knob` is above 0, its diameter. `thickness` is the bar's.
public component Meter { float value; float thickness; float knob; uint fill = ThemeAccent; uint track = ThemeInset; float radius = 8; }
prefab MeterBar : ui.Widget { ui.CustomDraw; Meter; }

public Entity meter(Entity parent, float value, float2 size, float thickness, uint fill = ThemeAccent, uint track = ThemeInset, float knob = 0, float radius = 8)
{
    return cmd.SpawnChild(parent, MeterBar, Meter(value, thickness, knob, fill, track, radius), ui.Box(float2(size.x, max(size.y, max(thickness, knob)))));
}

colour MeterLook(in Meter m, in ui.Box b, MeterBar, Pixel px)
{
    float2 size = float2(b.rect.z, m.thickness);
    float filled = max(round(size.x * m.value), m.radius > 0 && m.value > 0 ? min(m.thickness, 2 * m.radius) : 0), left = -0.5 * size.x;
    float4 c = Theme.colours[m.track], top = Theme.colours[m.fill];
    c.a *= ui.boxCoverage(px.local, size, m.radius);
    top.a *= ui.boxCoverage(px.local - float2(left + 0.5 * filled, 0), float2(filled, size.y), m.radius);
    c = ui.over(top, c);
    if (m.knob <= 0) return c;
    float4 knob = Theme.colours[ThemeTextBright];
    float x = clamp(left + size.x * m.value, left + 0.5 * m.knob, 0.5 * size.x - 0.5 * m.knob);
    knob.a *= saturate(0.5 * m.knob + 0.5 - length(px.local - float2(x, 0)));
    return ui.over(knob, c);
}

/// A switch that is on or off.
public component Toggle { uint on; uint fill = ThemeAccent; uint track = ThemeButton; }
prefab ToggleBox : ui.Widget { ui.CustomDraw; Toggle; }
public void toggle(Entity parent, bool on, float2 size, uint fill = ThemeAccent, uint track = ThemeButton)
{
    cmd.SpawnChild(parent, ToggleBox, Toggle(on ? 1 : 0, fill, track), ui.Box(size));
}

colour ToggleLook(in Toggle t, in ui.Box b, ToggleBox, Pixel px)
{
    float2 size = b.rect.zw;
    float4 c = Theme.colours[t.on != 0 ? t.fill : t.track], knob = float4(1, 1, 1, 1);
    c.a *= ui.boxCoverage(px.local, size, size.y);
    float x = (t.on != 0 ? 0.5 : -0.5) * (size.x - size.y);
    knob.a *= saturate(0.5 * size.y - 2 + 0.5 - length(px.local - float2(x, 0)));
    return ui.over(knob, c);
}

/// Sets the theme's colours, 0xRRGGBB each, in the order of ui.theme's constants.
public void setTheme(uint colours[22]) { for (uint i = 0; i < 22; i++) Theme.colours[i] = hex(colours[i]); }
/// Sets the colours of source code: plain, keyword, type, function, number, comment, punctuation.
public void setSyntax(uint colours[7]) { for (uint i = 0; i < 7; i++) Palette.syntax[i] = hex(colours[i]); }
/// Sets the colours of the timeline's rows: input, music, beats, streams, spawned, frame time. The playhead has a role of the theme.
public void setTracks(uint colours[6], uint playhead = ThemeAccent)
{
    for (uint i = 0; i < 6; i++) Palette.tracks[i] = hex(colours[i]);
    Palette.tracks[6] = Theme.colours[playhead];
}
