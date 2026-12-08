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

float4 uiDrawnRect(UiLaid l, UiLaidWorld lw)
{
    float4 b = uiUnpackWorld(lw).place.bounds(l.box);
    return float4(b.xy, b.zw - b.xy);
}

system ui2d_fill_rects
    after ui2d_layout
    each entity e (in UiFill f, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    if ((n.flags & UiFlagHidden) != 0u) { remove DrawRect from e; return; }
    add DrawRect(rect: uiDrawnRect(l, lw)) to e;
}

system ui2d_text_rects
    after ui2d_layout
    each entity e (in TextLine t, in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    if ((n.flags & UiFlagHidden) != 0u) { remove DrawRect from e; return; }
    add DrawRect(rect: uiDrawnRect(l, lw)) to e;
}
