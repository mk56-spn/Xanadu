module ui2d_draw;
use ui2d;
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

/// The box a line of text asks for, centred like every node's box.
public float4 uiTextBox(uint count, float size)
{
    float2 half = float2(textWidth(count, size), textHeight(size)) * 0.5;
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
