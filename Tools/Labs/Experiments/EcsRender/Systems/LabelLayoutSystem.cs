using System.Collections.Generic;
using Friflo.Engine.ECS.Systems;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Rendering.Text;

namespace Xanadu.Labs.Experiments.EcsRender.Systems;

/// <summary>
/// Lays out every label whose text or size is no longer what its glyphs were
/// made from: shaped and found in the atlas once, from the label's own
/// top-left corner, and kept until the label changes.
/// </summary>
internal sealed class LabelLayoutSystem(HostText text, DrawList list) : QuerySystem<Text, TextSize, LabelGlyphs>
{
    private readonly List<HostText.Placed> _placed = [];

    protected override void OnUpdate()
    {
        list.LaidOut = 0;
        foreach (var (texts, sizes, glyphs, entities) in Query.Chunks)
        {
            Span<Text> text = texts.Span;
            Span<TextSize> size = sizes.Span;
            Span<LabelGlyphs> made = glyphs.Span;
            for (int i = 0; i < entities.Length; i++)
            {
                if (ReferenceEquals(made[i].From, text[i].Value) && made[i].Size == size[i].Value)
                    continue;

                made[i] = LayOut(text[i].Value, size[i].Value);
                list.LaidOut++;
            }
        }
    }

    private LabelGlyphs LayOut(string line, int size)
    {
        FontFace face = text.Face(FontKind.Mono);
        text.Place(line, FontKind.Mono, size, new Vector2(0, face.Ascent(size)), _placed);
        var quads = new GlyphQuad[_placed.Count];
        const float texel = 1f / TextAtlas.Size;
        float width = 0;
        for (int i = 0; i < quads.Length; i++)
        {
            HostText.Placed p = _placed[i];
            AtlasGlyph g = p.Glyph;
            quads[i] = new GlyphQuad(p.X, p.Y, g.Width, g.Height,
                new Vector4(g.X, g.Y, g.X + g.Width, g.Y + g.Height) * texel, (short)g.Page);
            width = MathF.Max(width, p.X + g.Width);
        }

        return new LabelGlyphs { From = line, Size = size, Quads = quads, Width = width, Height = face.Height(size) };
    }
}
