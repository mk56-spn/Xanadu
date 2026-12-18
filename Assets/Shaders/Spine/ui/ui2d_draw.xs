module ui.ui2d_draw;
use ui.ui2d;
use ui.ui2d_theme;
use engine.text;

// ui2d nodes that draw themselves on the GPU: a node with `UiFill` paints a rounded rect over its laid box, one with
// `TextLine` its text (engine.text). Both draw through the `DrawRect` kept here on the node's laid box, in its tree's
// space, which for a tree spawned on the GPU is its target's pixels. (A tree mirrored from the CPU is drawn by the
// canvas, not here.) Give a node `Target` and `DrawOrder` to say where and in what order it draws.

/// A rounded rect's colour and corner radius.
public component UiFill {
    float4 colour;
    float radius;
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

/// Whether a node draws: shown, and on the stage unless it draws into a Target of its own. A node off the stage keeps
/// no DrawRect, so a tree far bigger than the stage costs draws only for what is on it.
bool uiDraws(Entity e, UiNode n, float4 rect)
{
    if ((n.flags & UiFlagHidden) != 0u) return false;
    if (has<Target>(e)) return true;
    return rect.x < UiStageSize.x && rect.y < UiStageSize.y && rect.x + rect.z > 0.0 && rect.y + rect.w > 0.0;
}

system ui2d_fill_rects
    after ui2d_layout
    each entity e (in UiFill f, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    float4 rect = uiDrawnRect(l, lw);
    if (!uiDraws(e, n, rect)) { remove DrawRect from e; return; }
    add DrawRect(rect: rect) to e;
}

system ui2d_text_rects
    after ui2d_layout
    each entity e (in TextLine t, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    float4 rect = uiDrawnRect(l, lw);
    if (!uiDraws(e, n, rect)) { remove DrawRect from e; return; }
    add DrawRect(rect: rect) to e;
}

system ui2d_image_rects
    after ui2d_layout
    each entity e (in UiImage img, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    float4 rect = uiDrawnRect(l, lw);
    if (!uiDraws(e, n, rect)) { remove DrawRect from e; return; }
    add DrawRect(rect: rect) to e;
}

// A node's fill: a rounded rect over its DrawRect, antialiased over a pixel.
system ui2d_fill_look
    each fragment px of entity e (in UiFill f)
{
    float2 inner = px.rectSize * 0.5 - float2(f.radius, f.radius);
    float2 q = abs(px.local) - inner;
    float d = length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - f.radius;
    merge float4(f.colour.rgb, f.colour.a * saturate(0.5 - d)) into e.target with blend mix;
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
