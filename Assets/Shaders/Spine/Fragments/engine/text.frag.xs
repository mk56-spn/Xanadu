module engine.text.frag;
use engine.text;

/// For a look that prints a few characters in its own pixels: line `t`'s ink at `p`, pixels from the line's top-left,
/// drawn `size` pixels to the em; 0..1, antialiased over a pixel from the field's spread, so it needs no derivatives and
/// may sit in a branch. 0 while the host has no font up.
float textInk(TextLine t, float2 p, float size)
{
    if (textFont == 0u || t.count == 0u)
        return 0.0;
    float s = size / TextEm;
    float2 cell = float2(TextCellW, TextCellH) * s;
    // The field falls from 1 to 0 over twice the spread, in texels at the em; per pixel at this size.
    float edge = 0.75 * 0.5 / (TextSpread * s);
    int column = int(floor(p.x / (TextAdvance * s)));
    float ink = 0.0;
    // A glyph's cell reaches into its neighbours' columns by the spread.
    for (int k = column - 1; k <= column + 1; k++)
    {
        if (k < 0 || k >= int(min(t.count, TextMost)))
            continue;
        float2 q = (p - float2(float(k) * TextAdvance - TextSpread, -TextSpread) * s) / cell;
        if (any(q < 0.0) || any(q > 1.0))
            continue;
        uint slot = clamp(textAt(t, uint(k)), TextFirst, TextFirst + TextCount - 1u) - TextFirst;
        float field = sampleTextureLod(textFont, float2((float(slot) + q.x) / float(TextCount), q.y), 0.0).a;
        ink = max(ink, smoothstep(0.5 - edge, 0.5 + edge, field));
    }
    return ink;
}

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
