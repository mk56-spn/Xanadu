module ui.words;
using ui.ui2d as ui;
using ui.theme as theme;
using engine.rich.rich as rich;
using engine.rich.glyphs;

// Rich text as a UI widget (Docs/xslang/reactive-ui.md §7).
// Lives outside ui2d so programs that don't use rich text never load the fonts or their passes.
// Words is NOT a Control: pointer clicks reach the ui.Button behind it.
//
// Call order in Frame():
//   ui.HandleInput();
//   React();
//   words.Layout();   // lays out rich text and writes Box.minSize
//   ui.Layout();
//   words.Sync();     // copies final DrawOrder/DrawRect/clip/affine and handles clipped links

/// Optional wrapping width in pixels. Zero wraps to the widget's Box.rect.z from the last frame (one frame late height).
public component Wrap { float width; }

/// One letter-reaction drive with a 1.28 s ring buffer (128 halves at 1/100 s).
/// Staggers longer than 1.28 s clamp to the oldest stored sample.
public struct LetterDrive {
    uint tagHash;           // span name hash to drive (0 = all spans)
    uint effectId;          // FNV-1a id of the effect function
    uint args[6];           // packed effect arguments
    float stagger;          // seconds per letter index
    float value;            // current drive amount
    float speed;            // current drive velocity
    float target;           // target drive amount
    float lastTime;         // last clock time sampled
    uint cursor;            // write index (0..127)
    uint history[64];       // 128 half floats packed two per word
};

/// Attached to Words entities that have `each letter` reactions (~0.6 KB).
public component Letters {
    uint count;
    LetterDrive drives[2];
}

public prefab Words {
    ui.Box;
    ui.Style;
    rich.Markup;
    rich.RichStyle;
    rich.RichState;
    DrawRect;
    DrawOrder;
    DynamicMesh;
    RichPlain;
}

/// Convenience helper for setting a Words prefab's markup.
public rich.Markup markup(uint words[], uint length) { return rich.markup(words, length); }
public rich.Markup markup(Characters words) { return rich.markup(words); }

/// Samples a LetterDrive's history `back` seconds ago (clamped to 1.28 s).
public float sampleDriveHistory(LetterDrive d, float back)
{
    if (d.stagger <= 0.0 || back <= 0.0) return d.value;
    float idx = clamp(back / 0.01, 0.0, 127.0);
    uint i0 = uint(floor(idx));
    uint i1 = min(i0 + 1u, 127u);
    float f = idx - float(i0);
    uint s0 = (d.cursor + 128u - i0) & 127u;
    uint s1 = (d.cursor + 128u - i1) & 127u;
    uint w0 = d.history[s0 >> 1];
    uint w1 = d.history[s1 >> 1];
    float v0 = f16tof32((s0 & 1u) == 0u ? (w0 & 0xFFFFu) : (w0 >> 16));
    float v1 = f16tof32((s1 & 1u) == 0u ? (w1 & 0xFFFFu) : (w1 >> 16));
    return lerp(v0, v1, f);
}

/// Lays out visible Words widgets and writes their laid size into Box.minSize.
public void Layout()
{
    PrepareWords();
    rich.Update();
    WriteWordSizes();
}

void PrepareWords(Entity e, in ui.Box b, in ui.Style st, ref rich.RichStyle rs, ref DrawRect r)
{
    if (has<ui.Hidden>(e)) return;
    if (st.textColour < theme.ThemeColours) rs.colour = theme.Theme.colours[st.textColour];
    float wrapW = has<Wrap>(e) ? (get<Wrap>(e).width > 0.0 ? get<Wrap>(e).width : b.rect.z) : 1e5;
    r.rect.z = max(wrapW, 1.0);
}

void WriteWordSizes(Entity e, ref ui.Box b, in rich.RichState rs)
{
    if (has<ui.Hidden>(e)) { b.minSize = float2(0.0, 0.0); return; }
    float minX = 1e9, maxX = -1e9;
    RichGlyph* glyphs = richGlyphs.slot(0) + rs.first;
    for (uint k = 0u; k < rs.glyphs; k++) {
        minX = min(minX, glyphs[k].at.x);
        maxX = max(maxX, glyphs[k].at.x + glyphAdvance(glyphs[k]));
    }
    float w = rs.glyphs > 0u ? max(maxX - minX, 0.0) : 0.0;
    b.minSize = float2(max(b.minSize.x, ceil(w) + 2.0 * float(b.padding.x)), max(b.minSize.y, ceil(rs.height) + 2.0 * float(b.padding.y)));
}

/// Advances LetterDrive histories along `time` (safe for pause/rewind).
public void StepLetters(Entity e, ref Letters ls)
{
    for (uint i = 0u; i < min(ls.count, 2u); i++) {
        LetterDrive d = ls.drives[i];
        int steps = int(floor((time - d.lastTime) / 0.01));
        if (steps > 0) {
            uint fill = uint(min(steps, 128));
            uint packed = f32tof16(d.value) & 0xFFFFu;
            for (uint s = 0u; s < fill; s++) {
                d.cursor = (d.cursor + 1u) & 127u;
                uint wi = d.cursor >> 1;
                if ((d.cursor & 1u) == 0u) d.history[wi] = (d.history[wi] & 0xFFFF0000u) | packed;
                else d.history[wi] = (d.history[wi] & 0x0000FFFFu) | (packed << 16);
            }
            d.lastTime += float(steps) * 0.01;
        }
        ls.drives[i] = d;
    }
}

/// Keeps DrawOrder/clip/link hover in sync after ui.Layout(). Hidden words draw nothing.
public void Sync()
{
    SyncWords();
    StepLetters();
}

void SyncWords(Entity e, in ui.Box b, ref rich.RichState rs, ref DrawRect r, ref DrawOrder order, ref DynamicMesh mesh)
{
    if (b.order == 0u) { mesh.count = 0u; rs.hover = 0u; return; }
    order.order = ui.WidgetOrder + b.order + 1u;
    r.rect = float4(b.rect.xy + float2(b.padding.x, b.padding.y), max(b.rect.zw - 2.0 * float2(b.padding), float2(1.0, 1.0)));
    r.cut = b.clip;
    // Links only hover when this Words widget is the top widget under the pointer (respects popups & clips).
    if (ui.PointerState.top != e) rs.hover = 0u;
}
