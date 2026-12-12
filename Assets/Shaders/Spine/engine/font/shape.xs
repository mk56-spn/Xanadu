module engine.font.shape;
use engine.font.sfnt;
use engine.font.fonts;
use engine.font.variations;
use engine.font.otl;
use engine.font.gsub;
use engine.font.gpos;

// Text shaping on the GPU, HarfBuzz's way for Latin, Greek and Cyrillic: a run of code points in one style becomes
// glyphs with advances and offsets. A thread fills a FontShaped (otl.xs) with code points, `fontShape` does the rest:
//   1. clusters: a mark (or ZWJ) joins the cluster of the code point before it; a cluster is named by its first
//      code point's index in the run;
//   2. marks in canonical order (a stable sort by combining class over each run of marks);
//   3. the run's script, from its first Latin, Greek or Cyrillic letter (DFLT when it has none);
//   4. cmap, GSUB (gsub.xs), advances from hmtx (+ HVAR), GPOS (gpos.xs), each lookup passing over the glyphs its
//      digest rules out (font_shape_digests, worked out once);
//   5. marks' advances zeroed (GDEF's mark class), default ignorables hidden (the space glyph, nothing wide), and a
//      mark's offset made relative to its own pen.
// Not done: Unicode composition and decomposition (a decomposed é stays e + U+0301, the acute placed by GPOS; a
// precomposed letter the font lacks is .notdef), fractions, cursive attachment, contextual positioning.
//
// Checked against HarfBuzz (uharfbuzz 0.57 / HarfBuzz 15) on Source Sans 3 through a Python mirror of this code:
// identical glyphs, clusters, advances and offsets on 24 000 random Latin / Greek / Cyrillic runs, except where
// HarfBuzz composes or decomposes.

/// The shaper's accelerator for Sans, worked out on the first frame and kept: a thread a lookup, each lookup's digest
/// of the glyphs it can start at (otl.xs), GSUB's lookups from 0 and GPOS's from 256. `made` is set by font_shape_runs
/// (runs.xs).
system font_shape_digests
    when font_shape_digests.made[0] == 0u
    each i < 512
{
    list uint4 digests[512];
    list uint made[1];

    uint* f = fontSans.slot(0u);
    FontFace face = fontFace(f);
    uint table = i < 256u ? face.gsub : face.gpos;
    uint l = i & 255u;
    uint4 d = uint4(0u, 0u, 0u, 0u);
    if (table != 0u && l < fontOtU16(f, table + fontOtU16(f, table + 8u)))
        d = fontOtDigestOf(f, fontOtLookup(f, table, l), i < 256u ? 7u : 9u);
    digests[i] = d;
}

/// A code point's script: 0 common (or one this shaper does not know), 1 Latin, 2 Greek, 3 Cyrillic.
uint fontShapeScript(uint cp)
{
    if ((cp >= 0x41u && cp <= 0x5Au) || (cp >= 0x61u && cp <= 0x7Au) || cp == 0xAAu || cp == 0xBAu) return 1u;
    if (cp >= 0xC0u && cp <= 0x24Fu) return cp == 0xD7u || cp == 0xF7u ? 0u : 1u;
    if ((cp >= 0x250u && cp <= 0x2AFu) || (cp >= 0x1D00u && cp <= 0x1D7Fu) || (cp >= 0x1E00u && cp <= 0x1EFFu)) return 1u;
    if ((cp >= 0x2C60u && cp <= 0x2C7Fu) || (cp >= 0xA720u && cp <= 0xA7FFu) || (cp >= 0xAB30u && cp <= 0xAB6Fu)) return 1u;
    if ((cp >= 0xFB00u && cp <= 0xFB06u) || (cp >= 0xFF21u && cp <= 0xFF3Au) || (cp >= 0xFF41u && cp <= 0xFF5Au)) return 1u;
    if (cp >= 0x370u && cp <= 0x3FFu)
        return cp == 0x374u || cp == 0x37Eu || cp == 0x385u || cp == 0x387u || (cp >= 0x3E2u && cp <= 0x3EFu) ? 0u : 2u;
    if (cp >= 0x1F00u && cp <= 0x1FFFu) return 2u;
    if (cp >= 0x400u && cp <= 0x52Fu) return cp == 0x485u || cp == 0x486u ? 0u : 3u;
    if ((cp >= 0x1C80u && cp <= 0x1C8Fu) || (cp >= 0x2DE0u && cp <= 0x2DFFu) || (cp >= 0xA640u && cp <= 0xA69Fu)) return 3u;
    return 0u;
}

/// Whether a code point continues the cluster before it: a combining mark of the blocks Latin, Greek and Cyrillic
/// text uses, a variation selector, ZWJ.
bool fontShapeIsMark(uint cp)
{
    return (cp >= 0x300u && cp <= 0x36Fu) || (cp >= 0x483u && cp <= 0x489u) || (cp >= 0x1AB0u && cp <= 0x1AFFu)
        || (cp >= 0x1DC0u && cp <= 0x1DFFu) || (cp >= 0x20D0u && cp <= 0x20FFu) || (cp >= 0xFE00u && cp <= 0xFE0Fu)
        || (cp >= 0xFE20u && cp <= 0xFE2Fu) || cp == 0x200Du;
}

/// Whether a code point is a default ignorable: shaped, then drawn as nothing and given no room.
bool fontShapeIsIgnorable(uint cp)
{
    return cp == 0xADu || cp == 0x34Fu || (cp >= 0x200Bu && cp <= 0x200Fu) || (cp >= 0x202Au && cp <= 0x202Eu)
        || (cp >= 0x2060u && cp <= 0x206Fu) || (cp >= 0xFE00u && cp <= 0xFE0Fu) || cp == 0xFEFFu;
}

/// A mark's canonical combining class (0 for anything else): exact for U+0300..U+036F, U+1DC0..U+1DFF and
/// U+20D0..U+20FF, the usual 230 or 220 elsewhere.
uint fontShapeCombining(uint cp)
{
    if (cp < 0x300u || !fontShapeIsMark(cp) || cp == 0x200Du || (cp >= 0xFE00u && cp <= 0xFE0Fu)) return 0u;
    if (cp > 0x36Fu) {
        if (cp == 0x1DCDu) return 234u;
        if (cp == 0x1DCEu) return 214u;
        if (cp == 0x1DD0u) return 202u;
        if (cp == 0x1DF6u) return 232u;
        if (cp == 0x1DF7u || cp == 0x1DF8u) return 228u;
        if (cp == 0x1DFAu) return 218u;
        if (cp == 0x1DFCu) return 233u;
        if (cp == 0x1DC2u || cp == 0x1DCAu || cp == 0x1DCFu || cp == 0x1DF9u || cp == 0x1DFDu || cp == 0x1DFFu
            || (cp >= 0x1AB5u && cp <= 0x1ABAu) || cp == 0x1ABDu || (cp >= 0x1ABFu && cp <= 0x1AC0u)
            || (cp >= 0xFE27u && cp <= 0xFE2Du) || cp == 0x20E8u || (cp >= 0x20ECu && cp <= 0x20EFu)) return 220u;
        if ((cp >= 0x20D2u && cp <= 0x20D3u) || (cp >= 0x20D8u && cp <= 0x20DAu) || (cp >= 0x20E5u && cp <= 0x20E6u)
            || (cp >= 0x20EAu && cp <= 0x20EBu)) return 1u;
        if ((cp >= 0x20DDu && cp <= 0x20E0u) || (cp >= 0x20E2u && cp <= 0x20E4u) || (cp >= 0x488u && cp <= 0x489u)
            || cp == 0x1ABEu) return 0u;
        return 230u;
    }
    if (cp <= 0x314u) return 230u;
    if (cp == 0x315u || cp == 0x31Au || cp == 0x358u) return 232u;
    if (cp <= 0x319u) return 220u;
    if (cp == 0x31Bu) return 216u;
    if (cp <= 0x320u) return 220u;
    if (cp <= 0x322u || cp == 0x327u || cp == 0x328u) return 202u;
    if (cp <= 0x333u) return 220u;
    if (cp <= 0x338u) return 1u;
    if (cp <= 0x33Cu) return 220u;
    if (cp <= 0x344u) return 230u;
    if (cp == 0x345u) return 240u;
    if (cp == 0x346u) return 230u;
    if (cp <= 0x349u) return 220u;
    if (cp <= 0x34Cu) return 230u;
    if (cp <= 0x34Eu) return 220u;
    if (cp == 0x34Fu) return 0u;
    if (cp <= 0x352u) return 230u;
    if (cp <= 0x356u) return 220u;
    if (cp == 0x357u) return 230u;
    if (cp <= 0x35Au) return 220u;
    if (cp == 0x35Bu) return 230u;
    if (cp == 0x35Cu || cp == 0x35Fu || cp == 0x362u) return 233u;
    if (cp <= 0x361u) return 234u;
    return 230u;
}

/// Empties a run.
void fontShapeClear(inout FontShaped b) { b.count = 0u; }

/// Adds code point `cp` to a run; false when it holds FontShapeRunMost already.
bool fontShapeAdd(inout FontShaped b, uint cp)
{
    if (b.count >= FontShapeRunMost) return false;
    b.info[b.count] = cp;
    b.cluster[b.count] = b.count;
    b.count++;
    return true;
}

/// Shapes a run of code points (fontShapeAdd) into glyphs, in place: each glyph's info word (its glyph in the low 16
/// bits), cluster and position (x advance, x offset, y offset, font units; y up), at the variation `coords`. Sans only
/// for now: `digests` is font_shape_digests.digests.
void fontShape(uint* f, FontFace face, float4 coords, uint4* digests, inout FontShaped b)
{
    uint n = min(b.count, FontShapeRunMost);
    b.count = n;
    for (uint k = 0u; k < n; k++)
        if (k == 0u || !fontShapeIsMark(b.info[k])) b.cluster[k] = k; else b.cluster[k] = b.cluster[k - 1u];
    // marks in canonical order
    for (uint k = 1u; k < n; k++) {
        uint cp = b.info[k];
        uint cc = fontShapeCombining(cp);
        if (cc == 0u) continue;
        uint q = k;
        while (q > 0u && fontShapeCombining(b.info[q - 1u]) > cc) { b.info[q] = b.info[q - 1u]; q--; }
        b.info[q] = cp;
    }
    uint script = 0u;
    for (uint k = 0u; k < n && script == 0u; k++) script = fontShapeScript(b.info[k]);
    // a CGJ stays a wall for GSUB only where it held marks apart (the class before it above the one after)
    uint walls[2] = { 0u, 0u };
    for (uint k = 0u; k < n; k++) {
        if (b.info[k] != 0x34Fu) continue;
        uint next = k + 1u < n ? fontShapeCombining(b.info[k + 1u]) : 0u;
        if (k == 0u || k + 1u >= n || (next != 0u && fontShapeCombining(b.info[k - 1u]) > next)) walls[k >> 5u] |= 1u << (k & 31u);
    }
    for (uint k = 0u; k < n; k++) {
        uint cp = b.info[k];
        uint flags = fontShapeIsIgnorable(cp) ? FontInfoIgnorable : 0u;
        if (cp == 0x200Cu) flags |= FontInfoZwnj;
        if (((walls[k >> 5u] >> (k & 31u)) & 1u) != 0u) flags |= FontInfoHidden;
        b.info[k] = fontOtProps(f, face, fontGlyph(f, face, cp)) | flags;
    }

    fontGsub(f, face, digests, script, b);
    for (uint k = 0u; k < b.count; k++) {
        uint g = b.info[k] & 0xFFFFu;
        b.pos[k] = int4(fontMetrics(f, face, g).x + int(round(fontVaryAdvance(f, face, g, coords))), 0, 0, 0);
    }
    fontGpos(f, face, digests, script, b);

    uint space = fontGlyph(f, face, 32u);
    for (uint k = 0u; k < b.count; k++) {
        if (fontOtClass(b.info[k]) == 3u) b.pos[k].x = 0;
        if ((b.info[k] & FontInfoIgnorable) != 0u) {
            b.info[k] = fontOtProps(f, face, space) | FontInfoIgnorable;
            b.pos[k] = int4(0, 0, 0, 0);
        }
    }
    // a mark's offset from its base's pen to its own: its base's offset added, the advances between taken away
    for (uint k = 0u; k < b.count; k++) {
        int j = b.pos[k].w - 1;
        if (j < 0 || j >= int(k)) continue;
        b.pos[k].y += b.pos[j].y;
        b.pos[k].z += b.pos[j].z;
        for (int q = j; q < int(k); q++) b.pos[k].y -= b.pos[q].x;
    }
}
