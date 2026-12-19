module ui.ui2d_draw;
use ui.ui2d;
use ui.ui2d_theme;
use engine.text;

// ui2d nodes that draw themselves on the GPU: a node with `UiFill` paints a rounded rect over its laid box, one with
// `TextLine` its text (engine.text). Both draw through the `DrawRect` kept here on the node's laid box, in its tree's
// space, which for a tree spawned on the GPU is its target's pixels. (A tree mirrored from the CPU is drawn by the
// canvas, not here.) Give a node `Target` and `DrawOrder` to say where and in what order it draws.

/// A rounded rect's colour, corner radius, and optional inner border stroke.
public component UiFill {
    float4 colour;
    float radius;
    float4 border = float4(0.0, 0.0, 0.0, 0.0);
    float borderWidth = 0.0;
}

/// Crisp procedural UI glyph kinds drawn inside a node's laid box (disclosure chevrons, dropdown arrows, status dots).
public const uint UiGlyphNone = 0u, UiGlyphChevronRight = 1u, UiGlyphChevronDown = 2u,
    UiGlyphChevronUp = 3u, UiGlyphChevronLeft = 4u, UiGlyphDot = 5u;

/// A crisp vector UI glyph centred inside its node's laid box.
public component UiGlyph {
    uint kind;
    float4 colour;
}

/// A surface shown in a node's laid box (a thumbnail, a preview): the Surface entity to sample, a tint, corner radius.
public component UiImage {
    Entity surface;
    float4 tint = float4(1.0, 1.0, 1.0, 1.0);
    float radius = 0.0;
}

/// The box a line of text asks for, centred like every node's box.
public float4 uiTextBox(TextLine t)
{
    float2 half = float2(textLineWidth(t), textHeight(t.size)) * 0.5;
    return float4(-half, half);
}

/// A control's box around its words (ui.ui2d_theme's metrics): the words' width with UiControlPad each side, by
/// UiControlHeight. Set it on the control (a container with main and cross UiAlignCenter, or UiAlignStart and padding
/// UiControlPad for words on the left), and uiTextBox on its words, so every control in a row stands the same height.
public float4 uiControlBox(TextLine t)
{
    float2 half = float2(textLineWidth(t) + 2.0 * UiControlPad, max(UiControlHeight, textHeight(t.size))) * 0.5;
    return float4(-half, half);
}

/// The design stage a tree with no Target of its own draws on (the host scales it to the window).
public const float2 UiStageSize = float2(1920.0, 1080.0);

float4 uiDrawnRect(UiLaid l, UiLaidWorld lw)
{
    float4 b = uiUnpackWorld(lw).place.bounds(l.box);
    return float4(b.xy, b.zw - b.xy);
}

/// Whether a node draws: shown (no node above it hidden or clipping it away), and on the stage unless it draws into a Target of its own.
/// A node off the stage, or wholly outside a clipping node above it, keeps no DrawRect, so a tree far bigger than
/// what shows costs draws only for what does.
bool uiDraws(Entity e, UiNode n, UiLaidWorld lw, float4 rect)
{
    if ((n.flags & UiFlagHidden) != 0u || uiUnpackWorld(lw).cut.state >= UiCutAway) return false;
    float4 cut = uiDrawnCut(lw);
    if (rect.x >= cut.z || rect.y >= cut.w || rect.x + rect.z <= cut.x || rect.y + rect.w <= cut.y) return false;
    if (has<Target>(e)) return true;
    return rect.x < UiStageSize.x && rect.y < UiStageSize.y && rect.x + rect.z > 0.0 && rect.y + rect.w > 0.0;
}

system ui2d_fill_rects
    after ui2d_layout
    each entity e (in UiFill f, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    float4 rect = uiDrawnRect(l, lw);
    if (!uiDraws(e, n, lw, rect)) { remove DrawRect from e; return; }
    add DrawRect(rect: rect, cut: uiDrawnCut(lw)) to e;
}

system ui2d_text_rects
    after ui2d_layout
    each entity e (in TextLine t, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    float4 rect = uiDrawnRect(l, lw);
    if (!uiDraws(e, n, lw, rect)) { remove DrawRect from e; return; }
    add DrawRect(rect: rect, cut: uiDrawnCut(lw)) to e;
}

system ui2d_image_rects
    after ui2d_layout
    each entity e (in UiImage img, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    float4 rect = uiDrawnRect(l, lw);
    if (!uiDraws(e, n, lw, rect)) { remove DrawRect from e; return; }
    add DrawRect(rect: rect, cut: uiDrawnCut(lw)) to e;
}

system ui2d_glyph_rects
    after ui2d_layout
    each entity e (in UiGlyph g, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    float4 rect = uiDrawnRect(l, lw);
    if (g.kind == UiGlyphNone || !uiDraws(e, n, lw, rect)) { remove DrawRect from e; return; }
    add DrawRect(rect: rect, cut: uiDrawnCut(lw)) to e;
}

// A node's fill: a rounded rect over its DrawRect, with an optional crisp inner border, antialiased over a pixel.
system ui2d_fill_look
    each fragment px of entity e (in UiFill f)
{
    float r = min(f.radius, min(px.rectSize.x, px.rectSize.y) * 0.5);
    float2 inner = px.rectSize * 0.5 - float2(r, r);
    float2 q = abs(px.local) - inner;
    float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - r;
    float outer = saturate(0.5 - d);
    float4 col = f.colour;
    if (f.borderWidth > 0.0 && f.border.a > 0.0) {
        float inside = saturate(0.5 - (d + f.borderWidth));
        float bAmt = (1.0 - inside) * f.border.a;
        float outA = bAmt + col.a * (1.0 - bAmt);
        float3 outRgb = outA > 1e-4 ? (f.border.rgb * bAmt + col.rgb * col.a * (1.0 - bAmt)) / outA : f.border.rgb;
        col = float4(outRgb, outA);
    }
    merge float4(col.rgb, col.a * outer) into e.target with blend mix;
}

float uiGlyphSeg(float2 p, float2 a, float2 b)
{
    float2 pa = p - a, ba = b - a;
    float h = saturate(dot(pa, ba) / max(dot(ba, ba), 1e-6));
    return length(pa - ba * h);
}

// A crisp vector glyph (chevrons, dots), antialiased over a pixel.
system ui2d_glyph_look
    each fragment px of entity e (in UiGlyph g)
{
    float s = min(px.rectSize.x, px.rectSize.y) * 0.28;
    float d = 1e4;
    if (g.kind == UiGlyphDot) {
        d = length(px.local) - s * 0.85;
    } else if (g.kind != UiGlyphNone) {
        float2 p = px.local;
        float2 q = p;
        if (g.kind == UiGlyphChevronLeft) q = float2(-p.x, p.y);
        else if (g.kind == UiGlyphChevronDown) q = float2(p.y, -p.x);
        else if (g.kind == UiGlyphChevronUp) q = float2(-p.y, p.x);
        float2 tip = float2(s * 0.45, 0.0);
        d = min(uiGlyphSeg(q, float2(-s * 0.45, -s * 0.85), tip),
            uiGlyphSeg(q, float2(-s * 0.45, s * 0.85), tip)) - 0.85;
    }
    merge float4(g.colour.rgb, g.colour.a * saturate(0.5 - d)) into e.target with blend mix;
}

// A node's surface, cut to its rounded rect: the surface fills DrawRect, tinted.
system ui2d_image_look
    each fragment px of entity e (in UiImage img)
{
    float2 inner = px.rectSize * 0.5 - float2(img.radius, img.radius);
    float2 q = abs(px.local) - inner;
    float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - img.radius;
    float4 c = sampleSurface(img.surface, px.uv) * img.tint;
    c.a *= saturate(0.5 - d);
    merge c into e.target with blend mix;
}
