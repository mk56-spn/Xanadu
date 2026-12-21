module engine.font.otl;
using engine.font.sfnt;

// OpenType layout's common tables, read on the GPU for shaping (engine.font.gsub, gpos, shape): Coverage and ClassDef,
// GDEF's glyph classes, the script / language system / feature / lookup lists, lookup flags, and the run of glyphs
// a shaper works on. HarfBuzz's semantics wherever they matter to what comes out (which glyphs a match steps over,
// how clusters merge); the shaper is checked against it glyph for glyph.

public const uint FontShapeRunMost = 64u;       // code points a run shapes
public const uint FontShapeMost = 96u;          // glyphs a shaped run can grow to (multiple substitutions)
public const uint FontShapeContextMost = 16u;   // glyphs a context's or a ligature's input matches
public const uint FontShapeLookupWords = 8u;    // lookups a table can apply: 32 a word
public const uint FontShapeNone = 0xFFFFFFFFu;  // no match, nothing applied, no glyph found

// A glyph's info word: the glyph (bits 0..15), its GDEF class (16..18: 1 base, 2 ligature, 3 mark, 4 component), a
// default ignorable (19), a ZWNJ (20), made by a multiple substitution (21), its place in that sequence (22..25), a
// CGJ that keeps marks apart (26), its mark attachment class (27..31).
public const uint FontInfoIgnorable = 1u << 19u;
public const uint FontInfoZwnj = 1u << 20u;
public const uint FontInfoMultiplied = 1u << 21u;
public const uint FontInfoHidden = 1u << 26u;
public const uint FontInfoKeep = (1u << 19u) | (1u << 20u) | (1u << 21u) | (15u << 22u) | (1u << 26u);  // what a substitution leaves

/// A run being shaped, HarfBuzz's buffer: code points in, then glyphs (info words), each glyph's cluster (the index of
/// the first code point it came from) and its position in font units: x advance, x offset, y offset (up), and the
/// glyph a mark is attached to + 1 (0: none).
public struct FontShaped {
    uint count;
    uint info[96];
    uint cluster[96];
    int4 pos[96];
};

// The font's numbers, big-endian, read a word at a time (engine.font.sfnt reads a byte at a time; the shaper reads a lot).
public uint fontOtU16(uint* f, uint o)
{
    uint s = (o & 3u) * 8u;
    uint w = f[o >> 2u];
    uint v = s < 24u ? w >> s : (w >> 24u) | (f[(o >> 2u) + 1u] << 8u);
    return ((v & 0xFFu) << 8u) | ((v >> 8u) & 0xFFu);
}
public int fontOtI16(uint* f, uint o) { return (int(fontOtU16(f, o)) << 16) >> 16; }
public uint fontOtU32(uint* f, uint o) { return (fontOtU16(f, o) << 16u) | fontOtU16(f, o + 2u); }

public uint fontOtClass(uint info) { return (info >> 16u) & 7u; }
public uint fontOtComp(uint info) { return (info >> 22u) & 15u; }

/// The coverage index of glyph `g` in the Coverage table at `t`, FontShapeNone when it is not covered.
public uint fontOtCoverage(uint* f, uint t, uint g)
{
    uint format = fontOtU16(f, t);
    uint lo = 0u, hi = fontOtU16(f, t + 2u);
    if (format == 1u) {
        while (lo < hi) {
            uint mid = (lo + hi) >> 1u;
            uint v = fontOtU16(f, t + 4u + 2u * mid);
            if (g < v) hi = mid;
            else if (g > v) lo = mid + 1u;
            else return mid;
        }
    } else if (format == 2u) {
        while (lo < hi) {
            uint mid = (lo + hi) >> 1u;
            uint r = t + 4u + 6u * mid;
            if (g < fontOtU16(f, r)) hi = mid;
            else if (g > fontOtU16(f, r + 2u)) lo = mid + 1u;
            else return fontOtU16(f, r + 4u) + g - fontOtU16(f, r);
        }
    }
    return FontShapeNone;
}

/// Glyph `g`'s class in the ClassDef table at `t` (0 for none, and for no table).
public uint fontOtClassOf(uint* f, uint t, uint g)
{
    if (t == 0u) return 0u;
    uint format = fontOtU16(f, t);
    if (format == 1u) {
        uint start = fontOtU16(f, t + 2u);
        if (g < start || g - start >= fontOtU16(f, t + 4u)) return 0u;
        return fontOtU16(f, t + 6u + 2u * (g - start));
    }
    if (format == 2u) {
        uint lo = 0u, hi = fontOtU16(f, t + 2u);
        while (lo < hi) {
            uint mid = (lo + hi) >> 1u;
            uint r = t + 4u + 6u * mid;
            if (g < fontOtU16(f, r)) hi = mid;
            else if (g > fontOtU16(f, r + 2u)) lo = mid + 1u;
            else return fontOtU16(f, r + 4u);
        }
    }
    return 0u;
}

/// A ClassDef or Coverage at `base` + the offset at `at`, 0 when the offset is null.
public uint fontOtAt(uint* f, uint base, uint at) { uint o = fontOtU16(f, at); return o == 0u ? 0u : base + o; }

/// Glyph `g`'s info word, its GDEF classes read (the flag bits are the caller's).
public uint fontOtProps(uint* f, FontFace face, uint g)
{
    if (face.gdef == 0u) return g;
    uint glyphClass = fontOtClassOf(f, fontOtAt(f, face.gdef, face.gdef + 4u), g);
    uint attachClass = fontOtClassOf(f, fontOtAt(f, face.gdef, face.gdef + 10u), g);
    return g | (min(glyphClass, 7u) << 16u) | (min(attachClass, 31u) << 27u);
}

/// Glyph `i` of the run becomes `g`, keeping its flags.
public void fontOtSet(uint* f, FontFace face, inout FontShaped b, uint i, uint g)
{
    b.info[i] = fontOtProps(f, face, g) | (b.info[i] & FontInfoKeep);
}

/// Lookup `index` of a GSUB or GPOS table: its offset.
public uint fontOtLookup(uint* f, uint table, uint index)
{
    uint list = table + fontOtU16(f, table + 8u);
    return list + fontOtU16(f, list + 2u + 2u * index);
}

/// Subtable `k` of a lookup, an extension (type `extension`: 7 in GSUB, 9 in GPOS) followed to what it holds: its
/// offset in .x, its type in .y.
public uint2 fontOtSubtable(uint* f, uint lookup, uint k, uint extension)
{
    uint type = fontOtU16(f, lookup);
    uint st = lookup + fontOtU16(f, lookup + 6u + 2u * k);
    if (type == extension && fontOtU16(f, st) == 1u) return uint2(st + fontOtU32(f, st + 4u), fontOtU16(f, st + 2u));
    return uint2(st, type);
}

/// Whether a lookup whose flag is `flag` passes over a glyph: the flag's IgnoreBaseGlyphs, IgnoreLigatures,
/// IgnoreMarks, its mark filtering set (GDEF's MarkGlyphSets) or its mark attachment class.
public bool fontOtSkips(uint* f, FontFace face, uint lookup, uint flag, uint info)
{
    uint c = fontOtClass(info);
    if (c == 1u && (flag & 2u) != 0u) return true;
    if (c == 2u && (flag & 4u) != 0u) return true;
    if (c != 3u) return false;
    if ((flag & 8u) != 0u) return true;
    if ((flag & 0x10u) != 0u) {
        uint set = fontOtU16(f, lookup + 6u + 2u * fontOtU16(f, lookup + 4u));
        uint sets = fontOtU16(f, face.gdef + 2u) >= 2u ? fontOtU16(f, face.gdef + 12u) : 0u;
        if (sets == 0u) return true;
        uint at = face.gdef + sets;
        if (set >= fontOtU16(f, at + 2u)) return true;
        return fontOtCoverage(f, at + fontOtU32(f, at + 4u + 4u * set), info & 0xFFFFu) == FontShapeNone;
    }
    return (flag >> 8u) != 0u && (info >> 27u) != min(flag >> 8u, 31u);
}

/// Whether a match steps over a glyph: the lookup skips it, or it is a default ignorable. `how` is 0 for GSUB's input
/// sequences, 1 for its backtrack and lookahead, 2 for GPOS: a ZWNJ stops input only, a CGJ that keeps marks apart
/// stops all of GSUB.
public bool fontOtPasses(uint* f, FontFace face, uint lookup, uint flag, uint info, uint how)
{
    if ((info & FontInfoIgnorable) != 0u) {
        if ((info & FontInfoHidden) != 0u) { if (how == 2u) return true; }
        else if ((info & FontInfoZwnj) == 0u || how != 0u) return true;
    }
    return fontOtSkips(f, face, lookup, flag, info);
}

/// The first glyph after `i` a match does not step over; b.count for none.
public uint fontOtNext(uint* f, FontFace face, uint lookup, inout FontShaped b, uint i, uint how)
{
    uint flag = fontOtU16(f, lookup + 2u);
    uint k = i + 1u;
    while (k < b.count && fontOtPasses(f, face, lookup, flag, b.info[k], how)) k++;
    return k;
}

/// The last glyph before `i` a match does not step over; FontShapeNone for none.
public uint fontOtPrev(uint* f, FontFace face, uint lookup, inout FontShaped b, uint i, uint how)
{
    uint flag = fontOtU16(f, lookup + 2u);
    uint k = i;
    while (k > 0u) {
        k--;
        if (!fontOtPasses(f, face, lookup, flag, b.info[k], how)) return k;
    }
    return FontShapeNone;
}

/// The tag a script is looked up by: 0 DFLT, 1 latn, 2 grek, 3 cyrl.
public uint fontOtScriptTag(uint script)
{
    if (script == 1u) return 0x6C61746Eu;
    if (script == 2u) return 0x6772656Bu;
    if (script == 3u) return 0x6379726Cu;
    return 0x44464C54u;
}

/// Every lookup of the features tagged in `tags` (up to 12; 0 ends them) for the script's default language system
/// (DFLT's, then latn's, when the font has none for the script) and its required feature, a bit a lookup in `want`.
public void fontOtCollect(uint* f, uint table, uint script, uint tags[12], inout uint want[8])
{
    for (uint k = 0u; k < FontShapeLookupWords; k++) want[k] = 0u;
    if (table == 0u) return;
    uint scripts = table + fontOtU16(f, table + 4u);
    uint features = table + fontOtU16(f, table + 6u);
    uint sys = 0u;
    for (uint pick = 0u; pick < 3u && sys == 0u; pick++) {
        uint tag = pick == 0u ? fontOtScriptTag(script) : pick == 1u ? 0x44464C54u : 0x6C61746Eu;
        uint lo = 0u, hi = fontOtU16(f, scripts);
        while (lo < hi) {
            uint mid = (lo + hi) >> 1u;
            uint v = fontOtU32(f, scripts + 2u + 6u * mid);
            if (tag < v) hi = mid;
            else if (tag > v) lo = mid + 1u;
            else { sys = scripts + fontOtU16(f, scripts + 6u + 6u * mid); break; }
        }
    }
    if (sys == 0u || fontOtU16(f, sys) == 0u) return;
    uint langSys = sys + fontOtU16(f, sys);
    uint required = fontOtU16(f, langSys + 2u);
    uint count = fontOtU16(f, langSys + 4u);
    for (uint k = 0u; k <= count; k++) {
        uint index = k == count ? required : fontOtU16(f, langSys + 6u + 2u * k);
        if (index == 0xFFFFu || index >= fontOtU16(f, features)) continue;
        uint tag = fontOtU32(f, features + 2u + 6u * index);
        bool wanted = k == count;
        for (uint t = 0u; t < 12u && tags[t] != 0u; t++) wanted = wanted || tags[t] == tag;
        if (!wanted) continue;
        uint feature = features + fontOtU16(f, features + 6u + 6u * index);
        for (uint q = 0u; q < fontOtU16(f, feature + 2u); q++) {
            uint lookup = fontOtU16(f, feature + 4u + 2u * q);
            if (lookup < 32u * FontShapeLookupWords) want[lookup >> 5u] |= 1u << (lookup & 31u);
        }
    }
}

// A lookup's digest (HarfBuzz's set digest): a bloom filter of the glyphs it can start at, a bit for a glyph's low six
// bits (x, y) and one for its next six (z, w). A glyph missing either bit is passed over without reading the lookup.

public void fontOtBit(inout uint2 m, uint b) { if (b < 32u) m.x |= 1u << b; else m.y |= 1u << (b - 32u); }
public bool fontOtHas(uint2 m, uint b) { return ((b < 32u ? m.x >> b : m.y >> (b - 32u)) & 1u) != 0u; }

/// Glyphs lo..hi added to a digest.
public void fontOtDigestAdd(inout uint4 d, uint lo, uint hi)
{
    uint2 low = d.xy, high = d.zw;
    if (hi - lo >= 63u) low = uint2(0xFFFFFFFFu, 0xFFFFFFFFu);
    else for (uint g = lo; g <= hi; g++) fontOtBit(low, g & 63u);
    if ((hi >> 6u) - (lo >> 6u) >= 63u) high = uint2(0xFFFFFFFFu, 0xFFFFFFFFu);
    else for (uint g = lo >> 6u; g <= hi >> 6u; g++) fontOtBit(high, g & 63u);
    d = uint4(low, high);
}

/// Whether glyph `g` may be in a digest's set.
public bool fontOtMay(uint4 d, uint g) { return fontOtHas(d.xy, g & 63u) && fontOtHas(d.zw, (g >> 6u) & 63u); }

/// Every glyph of the Coverage table at `t` added to a digest.
public void fontOtDigestCoverage(uint* f, uint t, inout uint4 d)
{
    uint format = fontOtU16(f, t), count = fontOtU16(f, t + 2u);
    for (uint k = 0u; k < count; k++) {
        if (format == 1u) { uint g = fontOtU16(f, t + 4u + 2u * k); fontOtDigestAdd(d, g, g); }
        else if (format == 2u) fontOtDigestAdd(d, fontOtU16(f, t + 4u + 6u * k), max(fontOtU16(f, t + 6u + 6u * k), fontOtU16(f, t + 4u + 6u * k)));
    }
}

/// The digest of the glyphs a lookup can start at (GSUB when `extension` is 7, GPOS when 9): its subtables' first
/// coverage, of the types the shaper applies.
public uint4 fontOtDigestOf(uint* f, uint lookup, uint extension)
{
    uint4 d = uint4(0u, 0u, 0u, 0u);
    for (uint k = 0u; k < fontOtU16(f, lookup + 4u); k++) {
        uint2 sub = fontOtSubtable(f, lookup, k, extension);
        uint st = sub.x, type = sub.y, format = fontOtU16(f, st);
        bool gsub = extension == 7u;
        bool plain = gsub ? type >= 1u && type <= 4u : type == 1u || type == 2u || (type >= 4u && type <= 6u);
        if (plain || (gsub && type == 6u && format != 3u)) fontOtDigestCoverage(f, st + fontOtU16(f, st + 2u), d);
        else if (gsub && type == 6u && format == 3u) {
            uint input = st + 4u + 2u * fontOtU16(f, st + 2u);
            if (fontOtU16(f, input) > 0u) fontOtDigestCoverage(f, st + fontOtU16(f, input + 2u), d);
        }
    }
    return d;
}

/// Clusters [s, e) become one, the lowest, reaching out over neighbours already in the clusters at either end.
public void fontOtMerge(inout FontShaped b, uint s, uint e)
{
    if (e <= s + 1u) return;
    uint c = b.cluster[s];
    for (uint k = s + 1u; k < e; k++) c = min(c, b.cluster[k]);
    while (e < b.count && b.cluster[e] == b.cluster[e - 1u]) e++;
    while (s > 0u && b.cluster[s - 1u] == b.cluster[s]) s--;
    for (uint k = s; k < e; k++) b.cluster[k] = c;
}

/// Takes glyph `i` out of the run.
public void fontOtRemove(inout FontShaped b, uint i)
{
    for (uint k = i; k + 1u < b.count; k++) { b.info[k] = b.info[k + 1u]; b.cluster[k] = b.cluster[k + 1u]; }
    b.count--;
}

/// Takes glyph `i` out of the run, a substitution having deleted it: its cluster, unless a neighbour shares it, goes
/// to the glyphs before it (or after, at the start).
public void fontOtDelete(inout FontShaped b, uint i)
{
    uint c = b.cluster[i];
    bool shared = (i + 1u < b.count && b.cluster[i + 1u] == c) || (i > 0u && b.cluster[i - 1u] == c);
    if (!shared && i > 0u) {
        uint old = b.cluster[i - 1u];
        for (uint k = i; k > 0u && c < old && b.cluster[k - 1u] == old; k--) b.cluster[k - 1u] = c;
    } else if (!shared && i + 1u < b.count) fontOtMerge(b, i, i + 2u);
    fontOtRemove(b, i);
}

/// Opens `n` places after glyph `i` (copies of it); false, and nothing done, when the run has no room for them.
public bool fontOtInsert(inout FontShaped b, uint i, uint n)
{
    if (b.count + n > FontShapeMost) return false;
    for (uint k = b.count; k > i + 1u; k--) { b.info[k - 1u + n] = b.info[k - 1u]; b.cluster[k - 1u + n] = b.cluster[k - 1u]; }
    for (uint k = 1u; k <= n; k++) { b.info[i + k] = b.info[i]; b.cluster[i + k] = b.cluster[i]; }
    b.count += n;
    return true;
}
