module ui.aero;
using engine.text as text;
using ui.ui2d as ui;
using ui.slider as slider;
using ui.setting_rows as rows;
using ui.side_popup as side;
using ui.theme;

// A Frutiger Aero skin for the side popup and its rows of settings: a sky over grass with bubbles rising through it, cards of white
// glass, and gel sliders and switches. It only draws: layout and input stay those of the widgets.
//
//     void Frame() { ui.HandleInput(); aero.Dress(); …; ui.Layout(); }

/// Gives the widgets this skin and the theme its colours. Call it after ui.HandleInput, which takes the host's colours.
public void Dress() { SetColours(); DressPanel(); DressHandle(); DressGroups(); DressTitles(); DressSliders(); DressSwitches(); }

const float3 White = float3(1, 1, 1);
const float3 Navy = float3(0.02, 0.17, 0.34);
const float3 Aqua = float3(0.05, 0.56, 0.93);
const float3 Leaf = float3(0.33, 0.76, 0.10);
const float3 Silver = float3(0.56, 0.67, 0.76);

void SetColours()
{
    Theme.colours[ThemeText] = float4(Navy, 1);
    Theme.colours[ThemeTextDim] = float4(0.02, 0.36, 0.62, 1);
    Theme.colours[ThemeTextBright] = float4(White, 1);
}

void DressPanel(Entity e, side.SidePopup, !ui.CustomDraw) { cmd.Add(e, ui.CustomDraw); }
void DressHandle(Entity e, side.Handle, !ui.CustomDraw) { cmd.Add(e, ui.CustomDraw); }
void DressGroups(Entity e, rows.Group, !ui.CustomDraw) { cmd.Add(e, ui.CustomDraw); }
void DressTitles(Entity e, rows.Title, !ui.CustomDraw) { cmd.Add(e, ui.CustomDraw); }
void DressSliders(Entity e, slider.SliderBar, !ui.Skinned) { cmd.Add(e, ui.Skinned); }
void DressSwitches(Entity e, slider.SwitchBox, !ui.Skinned) { cmd.Add(e, ui.Skinned); }

/// `top` drawn over `under`.
float4 over(float4 top, float4 under)
{
    float a = top.a + under.a * (1 - top.a);
    return float4((top.rgb * top.a + under.rgb * under.a * (1 - top.a)) / max(a, 1e-4), a);
}

/// Shiny plastic, `v` from its top (0) to its bottom (1): a pale gloss with a hard lower edge, and light gathered at the bottom.
float3 gel(float3 base, float v)
{
    float3 body = lerp(base * 0.78, min(base * 1.25 + 0.10, White), smoothstep(0.35, 1, v));
    float3 gloss = lerp(min(base * 1.15 + 0.06, White), White, lerp(0.70, 0.24, saturate(v * 2)));
    return lerp(gloss, body, smoothstep(0.46, 0.52, v));
}

/// A glass ball of radius `r` at `d` pixels from its centre.
float4 ball(float2 d, float r, float3 base)
{
    float2 n = d / r;
    float far = length(n);
    float3 c = lerp(base * 0.72, min(base * 1.3 + 0.12, White), smoothstep(-0.3, 1.0, n.y));
    c *= lerp(1, 0.72, smoothstep(0.78, 1, far));
    float gloss = saturate(1.2 - length((n - float2(0, -0.44)) / float2(0.74, 0.46))) * 4;
    c = lerp(c, White, saturate(gloss) * lerp(0.9, 0.25, saturate(n.y + 0.9)));
    return float4(c, saturate(r + 0.5 - length(d)));
}

/// A dark soft disc under a ball.
float4 ballShadow(float2 d, float r) { return float4(Navy, 0.45 * smoothstep(r + 3, r - 2, length(d - float2(0, 1.5)))); }

float hash(float n) { return frac(sin(n * 127.1) * 43758.5453); }

const float GrassHeight = 64, BubbleSpace = 40;
const uint Bubbles = 12;

/// Sky, sun, ribbons of light, bubbles and grass. `p` is from the panel's top left.
float3 scenery(float2 p, float2 size)
{
    float up = size.y - p.y, t = saturate(p.y / max(size.y - GrassHeight, 1));
    float3 c = lerp(float3(0.02, 0.36, 0.78), float3(0.10, 0.68, 0.94), smoothstep(0, 0.55, t));
    c = lerp(c, float3(0.74, 0.96, 0.98), smoothstep(0.5, 1, t));
    c = lerp(c, float3(1, 0.98, 0.80), exp(-length(p - float2(0.8 * size.x, size.y - GrassHeight - 14)) / 34));

    for (uint i = 0; i < 3; i++) {
        float along = p.x / size.x, middle = size.y * (0.22 + 0.27 * i) + 70 * sin(along * 3.2 + i * 1.9 + time * 0.12) - 90 * along;
        float d = p.y - middle;
        c = lerp(c, White, (d > 0 ? exp(-d / 46) : saturate(1 + d / 1.5)) * 0.24);
    }
    for (uint k = 0; k < Bubbles; k++) {
        float r = lerp(5, 21, hash(k + 0.5)), rise = frac(hash(k + 7.3) + time * lerp(0.012, 0.03, hash(k + 3.1)));
        float2 d = p - float2(size.x * hash(k + 11.7) + 9 * sin(time * 0.5 + k * 2.4), size.y + BubbleSpace - rise * (size.y + 2 * BubbleSpace));
        float far = length(d);
        if (far > r + 1) continue;
        float rim = smoothstep(0.55, 1, far / r), shine = smoothstep(0.30, 0.12, length(d / r - float2(-0.38, -0.42)));
        c = lerp(c, White, saturate(0.08 + 0.6 * rim * rim + 0.9 * shine) * saturate(r + 0.5 - far));
    }

    float back = GrassHeight - 12 + 15 * sin(p.x * 0.014 + 0.6), front = GrassHeight - 34 + 13 * sin(p.x * 0.017 + 3.6);
    c = lerp(c, lerp(float3(0.20, 0.62, 0.10), float3(0.72, 0.92, 0.28), saturate(up / back)), saturate(back - up + 0.5));
    c = lerp(c, lerp(float3(0.08, 0.46, 0.08), float3(0.52, 0.84, 0.16), saturate(up / front)), saturate(front - up + 0.5));
    return saturate(c);
}

const float PanelAlpha = 0.95;

colour PanelLook(in ui.Box b, side.SidePopup, Pixel px)
{
    float2 size = b.rect.zw, p = px.local + 0.5 * size;
    float4 c = float4(scenery(p, size), PanelAlpha);
    c = over(float4(White, 0.35 * exp(-p.x / 7)), c);
    c = over(float4(White, 0.9 * saturate(2 - p.x)), c);
    float4 thumb = ui.unpackThumb(b.thumb);
    if (thumb.z > 0) {
        float2 d = p - thumb.xy - 0.5 * thumb.zw;
        c = over(float4(gel(Aqua, d.x / thumb.z + 0.5), ui.boxCoverage(d, thumb.zw, 8)), c);
    }
    return c;
}

colour HandleLook(Entity e, in ui.Box b, in text.Text t, side.Handle, Pixel px)
{
    // The box goes on past the right edge, so only its left corners are round.
    float2 size = b.rect.zw, at = px.local - float2(8, 0), wide = size + float2(16, 0);
    bool used = ui.PointerState.hovered == e;
    float3 c = gel(used ? min(Aqua * 1.15 + 0.08, White) : Aqua, px.local.y / size.y + 0.5);
    c = lerp(White, c, ui.boxCoverage(at, wide - 3, 10.5));
    float words = text.textCoverage(t, b.rect, b.rect.xy + 0.5 * size + px.local);
    float shadow = text.textCoverage(t, b.rect, b.rect.xy + 0.5 * size + px.local - float2(0, 1));
    c = lerp(lerp(c, Navy, 0.6 * shadow), White, words);
    return float4(c, ui.boxCoverage(at, wide, 12));
}

/// The symbols of rows.Group.icon, at `d` pixels from the ball's centre.
float symbol(uint icon, float2 d)
{
    float far = length(d);
    if (icon == rows.IconCircle) return max(saturate(1.5 - abs(far - 6)), saturate(2.8 - far));
    if (icon == rows.IconSound) {
        float head = saturate(3.4 - length((d - float2(-2, 4)) * float2(0.85, 1.1)));
        float stem = ui.boxCoverage(d - float2(0.6, -1.5), float2(1.7, 11), 0.5);
        float flag = ui.boxCoverage(d - float2(2.8, -5.2 + 0.45 * d.x), float2(5, 3), 1);
        return max(head, max(stem, flag));
    }
    if (icon == rows.IconPause) return ui.boxCoverage(float2(abs(d.x) - 3.2, d.y), float2(3.4, 12), 1);
    if (icon == rows.IconStar) {
        // Inside a five-pointed star: behind the edge nearest in the tenth of it that `d` is in.
        float tenth = 6.2831853 / 10, around = abs(frac(atan2(d.x, -d.y) / (2 * tenth) + 0.5) - 0.5) * 2 * tenth;
        float2 q = far * float2(cos(around), sin(around)), tip = float2(9, 0), notch = 3.9 * float2(cos(tenth), sin(tenth)), edge = normalize(notch - tip);
        return saturate(0.5 - (q.x - tip.x) * edge.y + (q.y - tip.y) * edge.x);
    }
    float turn = atan2(d.y, d.x) * 8 / 6.2831853, side = abs(frac(turn) - 0.5) * 6.2831853 / 8 * far;
    float rays = saturate(1.4 - side) * saturate(far - 5) * saturate(8.6 - far);
    return max(saturate(4.2 - far), rays);
}

const float BandHeight = 44, Corner = 12;

colour GroupLook(in ui.Box b, in rows.Group g, Pixel px)
{
    // The card is a little smaller than the widget, to leave room for its shadow.
    float2 size = b.rect.zw - 4, p = px.local + 0.5 * size;
    float card = ui.boxCoverage(px.local, size, Corner), inside = ui.boxCoverage(px.local, size - 3, Corner - 1.5);
    float4 c = float4(White, lerp(0.86, 0.66, saturate(p.y / size.y)));
    float band = saturate(BandHeight - p.y);
    c = lerp(c, float4(gel(Aqua, p.y / BandHeight), 0.96), band);
    c = over(float4(Navy, 0.22 * saturate(1 - abs(p.y - BandHeight - 0.5))), c);
    c = lerp(float4(White, 0.95), c, inside);
    c.a *= card;
    c = over(c, float4(Navy, 0.35 * ui.boxCoverage(px.local - float2(0, 1), size + 2, Corner + 1) * (1 - card)));

    float2 d = p - float2(26, 0.5 * BandHeight);
    float3 base = g.icon == rows.IconCircle ? float3(0.96, 0.26, 0.58) : g.icon == rows.IconSound ? Leaf
        : g.icon == rows.IconLight ? float3(1, 0.62, 0.04)
        : g.icon == rows.IconStar ? float3(0.56, 0.36, 0.95) : float3(0.30, 0.45, 0.62);
    c = over(ballShadow(d, 14), c);
    c = over(float4(White, saturate(15 - length(d))), c);
    c = over(ball(d, 13, base), c);
    c = over(float4(base * 0.35, 0.5 * symbol(g.icon, d - float2(0, 1))), c);
    return over(float4(White, symbol(g.icon, d)), c);
}

colour TitleLook(in ui.Box b, in text.Text t, rows.Title, Pixel px)
{
    // Beside the ball and in the middle of the band, which GroupLook draws.
    float4 rect = b.rect + float4(36, -5, -36, 0);
    float2 at = b.rect.xy + 0.5 * b.rect.zw + px.local;
    float shadow = max(text.textCoverage(t, rect, at - float2(0, 1)), text.textCoverage(t, rect, at - float2(1, 1)));
    return over(float4(White, text.textCoverage(t, rect, at)), float4(Navy, 0.75 * shadow));
}

/// The white glass ball of a slider or switch. It glows while it is used.
float4 knob(float2 d, bool used, float4 under)
{
    float r = slider.Knob;
    float4 c = over(ballShadow(d, r), under);
    if (used) c = over(float4(0.55, 0.95, 1, 0.9 * smoothstep(r + 3, r, length(d))), c);
    c = over(float4(Aqua * 0.62, saturate(r + 0.5 - length(d))), c);
    return over(ball(d, r - 1, used ? float3(0.80, 0.97, 1) : float3(0.76, 0.87, 0.95)), c);
}

const float Tube = 10;

colour SliderLook(Entity e, in ui.Box b, in slider.Slider s, slider.SliderBar, ui.Skinned, Pixel px)
{
    float width = b.rect.z, at = slider.knobAt(s, width), v = px.local.y / Tube + 0.5;
    bool used = ui.PointerState.hovered == e || ui.PointerState.active == e;
    float3 empty = lerp(float3(0.42, 0.58, 0.70), float3(0.86, 0.94, 0.98), saturate(v));
    float3 c = px.local.x < at ? gel(Aqua, v) : empty;
    c = lerp(float3(0.10, 0.38, 0.60), c, ui.boxCoverage(px.local, float2(width, Tube) - 2, 4));
    return knob(px.local - float2(at, 0), used, float4(c, ui.boxCoverage(px.local, float2(width, Tube), 5)));
}

colour SwitchLook(Entity e, in ui.Box b, in slider.Switch s, slider.SwitchBox, ui.Skinned, Pixel px)
{
    float2 size = b.rect.zw - float2(0, 2);
    float3 base = lerp(Silver, Leaf, s.shown), c = gel(base, px.local.y / size.y + 0.5);
    c = lerp(base * 0.5, c, ui.boxCoverage(px.local, size - 2, 12));
    float reach = 0.5 * (size.x - size.y);
    return knob(px.local - float2(lerp(-reach, reach, s.shown), 0), ui.PointerState.hovered == e, float4(c, ui.boxCoverage(px.local, size, 12)));
}
