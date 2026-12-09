module ui.text_gradient.frag;
use ui.text_gradient;
use engine.canvas.frag;
import xanadu.art;

// The run of a row's text (ItemLook, linked to the row by MaterialRef): the canvas colour, tinted along the row's line.
// The row's DrawRect and Unit place the line on the screen.
system text_gradient_look
    each fragment px of entity e (in TextGradient g, in CanvasLook look, in DynamicMesh mesh, in DrawRect r, in Unit u)
{
    float4 c = canvasColour(px, look, mesh);
    float2 local = (px.worldPos.xy - (r.rect.xy + r.rect.zw * 0.5)) / u.pixels;
    float4 tint = Linear(g.start, g.end).coloured(local, g.startColour, g.endColour);
    merge float4(tint.rgb * c.rgb, tint.a * c.a) into e.target with blend mix;
}
