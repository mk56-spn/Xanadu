module learn.rich;
using engine.font.files as files;
using engine.font.cache as cache;
using engine.font.field as field;

component Shown { uint code; uint slot; }
prefab Cell { Shown; DrawRect; DrawOrder(1); }
prefab Sky { FillsTarget; DrawOrder(0); }
singleton Background : Sky { }

void Start()
{
    addCell(0, 'A'); addCell(1, 'g'); addCell(2, '&'); addCell(3, 'é');
    addCell(4, 'Ω'); addCell(5, 'Ж'); addCell(6, '♞'); addCell(7, '★');
    addCell(8, '🚀'); addCell(9, '🐉'); addCell(10, '→'); addCell(11, '❤');
}

void addCell(uint k, uint code)
{
    cmd.Spawn(Cell, Shown(code, cache.NoGlyph), DrawRect(float4(60 + 155 * (k % 12), 60, 140, 180)));
}

void Frame()
{
    cache.PrepareGlyphs();
    AskGlyphs();
    cache.DecodeGlyphs();
}

void AskGlyphs(ref Shown s)
{
    files.FontSet fonts = files.fontSet();
    uint2 pick = files.fontFallback(fonts, files.fontFaces(fonts), s.code, 0);
    s.slot = cache.requestGlyph(cache.glyphKey(pick.x, pick.y, pick.x == files.FontSans ? 700 : 0));
}

colour SkyLook(Background, Pixel px) { return float4(0.05, 0.06, 0.1, 1); }

colour CellLook(in Shown s, in DrawRect r, Pixel px)
{
    float4 c = float4(0.14, 0.16, 0.22, 1);
    if (s.slot == cache.NoGlyph) return c;
    cache.GlyphSlot* slot = cache.glyphSlots.slot(0) + s.slot;
    if (slot->count == 0) return c;
    float4 box = slot->box;
    float scale = min((r.rect.z - 20) / max(box.z - box.x, 1), (r.rect.w - 20) / max(box.w - box.y, 1));
    float2 p = (box.xy + box.zw) * 0.5 + float2(px.local.x, -px.local.y) / scale;
    float d = field.glyphDistance(cache.glyphCurves.slot(0), cache.glyphBands.slot(0), slot, p, 2 / scale) * scale;
    float ink = saturate(0.5 - d);
    return float4(lerp(c.rgb, float3(0.95, 0.95, 1), ink), 1);
}
