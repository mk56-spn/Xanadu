module engine.text.frag;
use engine.text;

// Doll 3: a glyph's distance field, edge at one half, antialiased over a screen pixel.
system text_look
    each fragment px of entity e (in TextLine t, in DynamicMesh mesh)
{
    TextGlyph g = mesh.at<TextGlyph>(px.primId);
    float field = sampleTexture(textFont, px.uv).a;
    float edge = max(fwidth(field) * 0.75, 1e-4);
    float ink = smoothstep(0.5 - edge, 0.5 + edge, field);
    merge float4(g.colour.rgb, g.colour.a * ink) into e.target with blend mix;
}
