module engine.font.sfnt;

// A TrueType / OpenType font read on the GPU, from its own file's bytes in a `pool Buffer … { bytes: "Fonts/…" }`.
// Nothing about the font is prepared on the CPU: the table directory, cmap, metrics, outlines, variations and the
// layout tables (GSUB, GPOS) are all read here, by the systems that need them, from a `uint*` to the file.
// Numbers in a font file are big-endian; the buffer holds the file's bytes in order, four a word, low byte first.

/// A table's tag as a number, first letter highest ('cmap' is 0x636D6170).
public const uint FontTagCmap = 0x636D6170u;
public const uint FontTagHead = 0x68656164u;
public const uint FontTagHhea = 0x68686561u;
public const uint FontTagHmtx = 0x686D7478u;
public const uint FontTagMaxp = 0x6D617870u;
public const uint FontTagLoca = 0x6C6F6361u;
public const uint FontTagGlyf = 0x676C7966u;
public const uint FontTagGsub = 0x47535542u;
public const uint FontTagGpos = 0x47504F53u;
public const uint FontTagGdef = 0x47444546u;
public const uint FontTagGvar = 0x67766172u;
public const uint FontTagHvar = 0x48564152u;
public const uint FontTagFvar = 0x66766172u;
public const uint FontTagAvar = 0x61766172u;

public uint fontU8(uint* f, uint o) { return (f[o >> 2u] >> ((o & 3u) * 8u)) & 0xFFu; }
public uint fontU16(uint* f, uint o) { return (fontU8(f, o) << 8u) | fontU8(f, o + 1u); }
public int fontI16(uint* f, uint o) { return (int(fontU16(f, o)) << 16) >> 16; }
public int fontI8(uint* f, uint o) { return (int(fontU8(f, o)) << 24) >> 24; }
uint fontU24(uint* f, uint o) { return (fontU8(f, o) << 16u) | fontU16(f, o + 1u); }
public uint fontU32(uint* f, uint o) { return (fontU16(f, o) << 16u) | fontU16(f, o + 2u); }
public float fontF2Dot14(uint* f, uint o) { return float(fontI16(f, o)) / 16384.0; }
public float fontFixed(uint* f, uint o) { return float(int(fontU32(f, o))) / 65536.0; }

/// Where a font's tables are and the numbers every reader needs: found from the table directory by `fontFace`.
public struct FontFace {
    uint cmap;          // the cmap subtable used (format 12 if there is one, else 4), 0 for none
    uint cmapFormat;
    uint glyf;
    uint loca;
    uint hmtx;
    uint hmetrics;      // hhea.numberOfHMetrics
    uint glyphs;        // maxp.numGlyphs
    uint longLoca;      // head.indexToLocFormat
    uint gsub;
    uint gpos;
    uint gdef;
    uint gvar;
    uint hvar;
    uint fvar;
    uint avar;
    uint upem;
    int ascender;
    int descender;
    int lineGap;
    uint axes;          // fvar's axis count, 0 for a static font
};

/// The table tagged `tag`: its offset, 0 when the font has none.
uint fontTable(uint* f, uint tag)
{
    uint count = fontU16(f, 4u);
    for (uint i = 0u; i < count; i++) {
        uint rec = 12u + 16u * i;
        if (fontU32(f, rec) == tag) return fontU32(f, rec + 8u);
    }
    return 0u;
}

/// The face of the font at `f`.
public FontFace fontFace(uint* f)
{
    FontFace face;
    uint count = fontU16(f, 4u);
    face.cmap = 0u; face.cmapFormat = 0u; face.glyf = 0u; face.loca = 0u; face.hmtx = 0u; face.gsub = 0u;
    face.gpos = 0u; face.gdef = 0u; face.gvar = 0u; face.hvar = 0u; face.fvar = 0u; face.avar = 0u;
    uint head = 0u, hhea = 0u, maxp = 0u, cmap = 0u;
    for (uint i = 0u; i < count; i++) {
        uint rec = 12u + 16u * i;
        uint tag = fontU32(f, rec), at = fontU32(f, rec + 8u);
        if (tag == FontTagCmap) cmap = at;
        else if (tag == FontTagHead) head = at;
        else if (tag == FontTagHhea) hhea = at;
        else if (tag == FontTagMaxp) maxp = at;
        else if (tag == FontTagHmtx) face.hmtx = at;
        else if (tag == FontTagLoca) face.loca = at;
        else if (tag == FontTagGlyf) face.glyf = at;
        else if (tag == FontTagGsub) face.gsub = at;
        else if (tag == FontTagGpos) face.gpos = at;
        else if (tag == FontTagGdef) face.gdef = at;
        else if (tag == FontTagGvar) face.gvar = at;
        else if (tag == FontTagHvar) face.hvar = at;
        else if (tag == FontTagFvar) face.fvar = at;
        else if (tag == FontTagAvar) face.avar = at;
    }
    face.upem = head != 0u ? fontU16(f, head + 18u) : 1000u;
    face.longLoca = head != 0u ? fontU16(f, head + 50u) : 0u;
    face.ascender = hhea != 0u ? fontI16(f, hhea + 4u) : 800;
    face.descender = hhea != 0u ? fontI16(f, hhea + 6u) : -200;
    face.lineGap = hhea != 0u ? fontI16(f, hhea + 8u) : 0;
    face.hmetrics = hhea != 0u ? fontU16(f, hhea + 34u) : 0u;
    face.glyphs = maxp != 0u ? fontU16(f, maxp + 4u) : 0u;
    face.axes = face.fvar != 0u ? fontU16(f, face.fvar + 8u) : 0u;
    // cmap: the Unicode full repertoire (format 12) beats the BMP one (format 4).
    if (cmap != 0u) {
        uint tables = fontU16(f, cmap + 2u);
        for (uint i = 0u; i < tables; i++) {
            uint rec = cmap + 4u + 8u * i;
            uint platform = fontU16(f, rec), encoding = fontU16(f, rec + 2u);
            uint sub = cmap + fontU32(f, rec + 4u);
            uint format = fontU16(f, sub);
            bool unicode = platform == 0u || (platform == 3u && (encoding == 1u || encoding == 10u));
            if (!unicode) continue;
            if (format == 12u && face.cmapFormat != 12u) { face.cmap = sub; face.cmapFormat = 12u; }
            else if (format == 4u && face.cmapFormat == 0u) { face.cmap = sub; face.cmapFormat = 4u; }
        }
    }
    return face;
}

/// The glyph for a code point (0, .notdef, when the font has none).
public uint fontGlyph(uint* f, FontFace face, uint cp)
{
    if (face.cmapFormat == 12u) {
        uint groups = fontU32(f, face.cmap + 12u);
        uint lo = 0u, hi = groups;
        while (lo < hi) {
            uint mid = (lo + hi) >> 1u;
            uint g = face.cmap + 16u + 12u * mid;
            if (cp < fontU32(f, g)) hi = mid;
            else if (cp > fontU32(f, g + 4u)) lo = mid + 1u;
            else return fontU32(f, g + 8u) + cp - fontU32(f, g);
        }
        return 0u;
    }
    if (face.cmapFormat == 4u && cp <= 0xFFFFu) {
        uint segs = fontU16(f, face.cmap + 6u) >> 1u;
        uint ends = face.cmap + 14u;
        uint starts = ends + 2u * segs + 2u;
        uint deltas = starts + 2u * segs;
        uint ranges = deltas + 2u * segs;
        uint lo = 0u, hi = segs;
        while (lo < hi) {
            uint mid = (lo + hi) >> 1u;
            if (fontU16(f, ends + 2u * mid) < cp) lo = mid + 1u; else hi = mid;
        }
        if (lo >= segs) return 0u;
        uint start = fontU16(f, starts + 2u * lo);
        if (cp < start) return 0u;
        uint delta = fontU16(f, deltas + 2u * lo);
        uint range = fontU16(f, ranges + 2u * lo);
        if (range == 0u) return (cp + delta) & 0xFFFFu;
        uint g = fontU16(f, ranges + 2u * lo + range + 2u * (cp - start));
        return g == 0u ? 0u : (g + delta) & 0xFFFFu;
    }
    return 0u;
}

/// A glyph's advance and left side bearing, font units, at the default instance.
public int2 fontMetrics(uint* f, FontFace face, uint gid)
{
    if (face.hmtx == 0u || face.hmetrics == 0u) return int2(int(face.upem) / 2, 0);
    if (gid < face.hmetrics) return int2(int(fontU16(f, face.hmtx + 4u * gid)), fontI16(f, face.hmtx + 4u * gid + 2u));
    int adv = int(fontU16(f, face.hmtx + 4u * (face.hmetrics - 1u)));
    return int2(adv, fontI16(f, face.hmtx + 4u * face.hmetrics + 2u * (gid - face.hmetrics)));
}

/// A glyph's bytes in glyf: offset and length (length 0: an empty glyph, a space).
public uint2 fontGlyphData(uint* f, FontFace face, uint gid)
{
    if (gid >= face.glyphs || face.glyf == 0u) return uint2(0u, 0u);
    uint a, b;
    if (face.longLoca != 0u) { a = fontU32(f, face.loca + 4u * gid); b = fontU32(f, face.loca + 4u * gid + 4u); }
    else { a = fontU16(f, face.loca + 2u * gid) * 2u; b = fontU16(f, face.loca + 2u * gid + 2u) * 2u; }
    return uint2(face.glyf + a, b > a ? b - a : 0u);
}

/// A code point from UTF-8 at byte `i` of `bytes` (low byte first, as `string`s and richBytes hold text), and how many
/// bytes it took; a broken sequence reads as U+FFFD, one byte long.
public uint2 fontUtf8(uint* bytes, uint i, uint end)
{
    uint b0 = (bytes[i >> 2u] >> ((i & 3u) * 8u)) & 0xFFu;
    if (b0 < 0x80u) return uint2(b0, 1u);
    uint len = b0 >= 0xF0u ? 4u : b0 >= 0xE0u ? 3u : b0 >= 0xC0u ? 2u : 0u;
    if (len == 0u || i + len > end) return uint2(0xFFFDu, 1u);
    uint cp = b0 & (0x7Fu >> len);
    for (uint k = 1u; k < len; k++) {
        uint b = (bytes[(i + k) >> 2u] >> (((i + k) & 3u) * 8u)) & 0xFFu;
        if ((b & 0xC0u) != 0x80u) return uint2(0xFFFDu, 1u);
        cp = (cp << 6u) | (b & 0x3Fu);
    }
    return uint2(cp, len);
}
