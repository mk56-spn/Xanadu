module engine.font.gsub;
using engine.font.sfnt;
using engine.font.otl;

// GSUB on the GPU: glyph substitution over a run (engine.font.otl's FontShaped). Lookup types 1 (single), 2 (multiple),
// 3 (alternate: the first), 4 (ligature), 6 (chaining context, formats 1..3) and 7 (extension). Every lookup of the
// wanted features runs over the whole run in lookup-index order, as HarfBuzz does. A chaining context's nested
// lookups must be of types 1..4 (Slang has no recursion; a nested context is passed over).

/// The GSUB features shaped for horizontal text, as HarfBuzz applies them by default (fractions aside).
void fontGsubFeatures(inout uint tags[12])
{
    tags[0] = 0x63636D70u;  // ccmp
    tags[1] = 0x6C6F636Cu;  // locl
    tags[2] = 0x726C6967u;  // rlig
    tags[3] = 0x6C696761u;  // liga
    tags[4] = 0x636C6967u;  // clig
    tags[5] = 0x63616C74u;  // calt
    tags[6] = 0x72636C74u;  // rclt
    tags[7] = 0x7276726Eu;  // rvrn
    tags[8] = 0x6C747261u;  // ltra
    tags[9] = 0x6C74726Du;  // ltrm
    tags[10] = 0u;
    tags[11] = 0u;
}

/// A single, multiple, alternate or ligature lookup at glyph `i`: the place to go on from (after what it replaced),
/// FontShapeNone when no subtable applies.
uint fontGsubSimple(uint* f, FontFace face, uint lookup, inout FontShaped b, uint i)
{
    uint g = b.info[i] & 0xFFFFu;
    for (uint k = 0u; k < fontOtU16(f, lookup + 4u); k++) {
        uint2 sub = fontOtSubtable(f, lookup, k, 7u);
        uint st = sub.x, type = sub.y;
        uint format = fontOtU16(f, st);
        uint cov = fontOtCoverage(f, st + fontOtU16(f, st + 2u), g);
        if (cov == FontShapeNone) continue;
        if (type == 1u) {
            if (format == 1u) { fontOtSet(f, face, b, i, uint(int(g) + fontOtI16(f, st + 4u)) & 0xFFFFu); return i + 1u; }
            if (format == 2u && cov < fontOtU16(f, st + 4u)) { fontOtSet(f, face, b, i, fontOtU16(f, st + 6u + 2u * cov)); return i + 1u; }
        } else if (type == 2u || type == 3u) {
            if (format != 1u || cov >= fontOtU16(f, st + 4u)) continue;
            uint seq = st + fontOtU16(f, st + 6u + 2u * cov);
            uint n = fontOtU16(f, seq);
            if (type == 3u) {
                if (n == 0u) continue;
                fontOtSet(f, face, b, i, fontOtU16(f, seq + 2u));
                return i + 1u;
            }
            if (n == 0u) { fontOtDelete(b, i); return i; }
            if (!fontOtInsert(b, i, n - 1u)) return FontShapeNone;
            for (uint q = 0u; q < n; q++) {
                b.info[i + q] = (b.info[i + q] & ~(15u << 22u)) | FontInfoMultiplied | (min(q, 15u) << 22u);
                fontOtSet(f, face, b, i + q, fontOtU16(f, seq + 2u + 2u * q));
            }
            return i + n;
        } else if (type == 4u) {
            if (format != 1u || cov >= fontOtU16(f, st + 4u)) continue;
            uint set = st + fontOtU16(f, st + 6u + 2u * cov);
            for (uint l = 0u; l < fontOtU16(f, set); l++) {
                uint lig = set + fontOtU16(f, set + 2u + 2u * l);
                uint comps = fontOtU16(f, lig + 2u);
                if (comps == 0u || comps > FontShapeContextMost) continue;
                uint at[16];
                at[0] = i;
                bool ok = true;
                for (uint c = 1u; c < comps && ok; c++) {
                    at[c] = fontOtNext(f, face, lookup, b, at[c - 1u], 0u);
                    ok = at[c] < b.count && (b.info[at[c]] & 0xFFFFu) == fontOtU16(f, lig + 2u + 2u * c);
                }
                if (!ok) continue;
                uint last = at[comps - 1u];
                fontOtMerge(b, i, last + 1u);
                b.info[i] &= ~(FontInfoMultiplied | (15u << 22u));
                fontOtSet(f, face, b, i, fontOtU16(f, lig));
                for (uint c = comps - 1u; c > 0u; c--) fontOtRemove(b, at[c]);
                return last + 2u - comps;
            }
        }
    }
    return FontShapeNone;
}

/// Item `k` of a chain rule's sequence at `at` against glyph `g`: the glyph itself (format 1) or its class in `def`
/// (format 2).
bool fontGsubIs(uint* f, uint at, uint k, uint g, bool classes, uint def)
{
    return (classes ? fontOtClassOf(f, def, g) : g) == fontOtU16(f, at + 2u * k);
}

/// A format 1 or 2 chain rule at glyph `i`: its input's length (positions in `at`), 0 when it does not match.
/// `defs` holds the backtrack, input and lookahead ClassDefs for format 2.
uint fontGsubRule(uint* f, FontFace face, uint lookup, inout FontShaped b, uint i, uint rule, bool classes, uint3 defs,
    inout uint at[16])
{
    uint backs = fontOtU16(f, rule);
    uint input = rule + 2u + 2u * backs;
    uint inputs = fontOtU16(f, input);
    if (inputs == 0u || inputs > FontShapeContextMost) return 0u;
    uint ahead = input + 2u * inputs;
    at[0] = i;
    for (uint c = 1u; c < inputs; c++) {
        at[c] = fontOtNext(f, face, lookup, b, at[c - 1u], 0u);
        if (at[c] >= b.count || !fontGsubIs(f, input + 2u, c - 1u, b.info[at[c]] & 0xFFFFu, classes, defs.y)) return 0u;
    }
    uint p = i;
    for (uint c = 0u; c < backs; c++) {
        p = fontOtPrev(f, face, lookup, b, p, 1u);
        if (p == FontShapeNone || !fontGsubIs(f, rule + 2u, c, b.info[p] & 0xFFFFu, classes, defs.x)) return 0u;
    }
    p = at[inputs - 1u];
    for (uint c = 0u; c < fontOtU16(f, ahead); c++) {
        p = fontOtNext(f, face, lookup, b, p, 1u);
        if (p >= b.count || !fontGsubIs(f, ahead + 2u, c, b.info[p] & 0xFFFFu, classes, defs.z)) return 0u;
    }
    return inputs;
}

/// A chaining context subtable (formats 1..3) at glyph `i`: its nested lookups applied, each at its input glyph, and
/// the place after its input to go on from; 0 when it does not match.
uint fontGsubContext(uint* f, FontFace face, uint table, uint lookup, uint st, inout FontShaped b, uint i)
{
    uint format = fontOtU16(f, st);
    uint g = b.info[i] & 0xFFFFu;
    uint at[16];
    uint inputs = 0u, records = 0u;
    if (format == 1u || format == 2u) {
        uint cov = fontOtCoverage(f, st + fontOtU16(f, st + 2u), g);
        if (cov == FontShapeNone) return 0u;
        uint3 defs = uint3(0u, 0u, 0u);
        uint set = cov, sets = st + 4u;
        if (format == 2u) {
            defs = uint3(fontOtAt(f, st, st + 4u), fontOtAt(f, st, st + 6u), fontOtAt(f, st, st + 8u));
            set = fontOtClassOf(f, defs.y, g);
            sets = st + 10u;
        }
        if (set >= fontOtU16(f, sets) || fontOtU16(f, sets + 2u + 2u * set) == 0u) return 0u;
        uint rules = st + fontOtU16(f, sets + 2u + 2u * set);
        for (uint r = 0u; r < fontOtU16(f, rules) && inputs == 0u; r++) {
            uint rule = rules + fontOtU16(f, rules + 2u + 2u * r);
            inputs = fontGsubRule(f, face, lookup, b, i, rule, format == 2u, defs, at);
            uint ahead = rule + 2u + 2u * fontOtU16(f, rule) + 2u * inputs;
            records = ahead + 2u + 2u * fontOtU16(f, ahead);
        }
        if (inputs == 0u) return 0u;
    } else if (format == 3u) {
        uint backs = fontOtU16(f, st + 2u);
        uint input = st + 4u + 2u * backs;
        inputs = fontOtU16(f, input);
        if (inputs == 0u || inputs > FontShapeContextMost) return 0u;
        uint ahead = input + 2u + 2u * inputs;
        at[0] = i;
        for (uint c = 0u; c < inputs; c++) {
            if (c > 0u) {
                at[c] = fontOtNext(f, face, lookup, b, at[c - 1u], 0u);
                if (at[c] >= b.count) return 0u;
            }
            if (fontOtCoverage(f, st + fontOtU16(f, input + 2u + 2u * c), b.info[at[c]] & 0xFFFFu) == FontShapeNone) return 0u;
        }
        uint p = i;
        for (uint c = 0u; c < backs; c++) {
            p = fontOtPrev(f, face, lookup, b, p, 1u);
            if (p == FontShapeNone || fontOtCoverage(f, st + fontOtU16(f, st + 4u + 2u * c), b.info[p] & 0xFFFFu) == FontShapeNone) return 0u;
        }
        p = at[inputs - 1u];
        for (uint c = 0u; c < fontOtU16(f, ahead); c++) {
            p = fontOtNext(f, face, lookup, b, p, 1u);
            if (p >= b.count || fontOtCoverage(f, st + fontOtU16(f, ahead + 2u + 2u * c), b.info[p] & 0xFFFFu) == FontShapeNone) return 0u;
        }
        records = ahead + 2u + 2u * fontOtU16(f, ahead);
    } else return 0u;

    // The nested lookups in order; one that grows or shrinks the run moves the input positions after it (HarfBuzz's
    // apply_lookup).
    int end = int(at[inputs - 1u]) + 1;
    int count = int(inputs);
    uint lookups = fontOtU16(f, table + fontOtU16(f, table + 8u));
    for (uint r = 0u; r < fontOtU16(f, records); r++) {
        int idx = int(fontOtU16(f, records + 2u + 4u * r));
        uint index = fontOtU16(f, records + 4u + 4u * r);
        if (idx >= count || index >= lookups) continue;
        int pos = int(at[idx]);
        if (pos >= int(b.count)) continue;
        int before = int(b.count);
        if (fontGsubSimple(f, face, fontOtLookup(f, table, index), b, uint(pos)) == FontShapeNone) continue;
        int delta = int(b.count) - before;
        if (delta == 0) continue;
        end += delta;
        if (end < pos) { delta += pos - end; end = pos; }
        int next = idx + 1;
        if (delta > 0) {
            if (delta + count > int(FontShapeContextMost)) break;
            for (int q = count - 1; q >= next; q--) at[q + delta] = at[q];
        } else {
            delta = max(delta, next - count);
            next -= delta;
            for (int q = next; q < count; q++) at[q + delta] = at[q];
        }
        next += delta;
        count += delta;
        for (int q = idx + 1; q < next; q++) at[q] = at[q - 1] + 1u;
        for (int q = next; q < count; q++) at[q] = uint(int(at[q]) + delta);
    }
    return uint(max(end, int(i) + 1));
}

/// Lookup `lookup` of the GSUB table at `table` applied at glyph `i`: the place to go on from, FontShapeNone when
/// no subtable applies.
uint fontGsubApply(uint* f, FontFace face, uint table, uint lookup, inout FontShaped b, uint i)
{
    if (fontOtU16(f, lookup + 4u) == 0u) return FontShapeNone;
    if (fontOtSubtable(f, lookup, 0u, 7u).y != 6u) return fontGsubSimple(f, face, lookup, b, i);
    for (uint k = 0u; k < fontOtU16(f, lookup + 4u); k++) {
        uint2 sub = fontOtSubtable(f, lookup, k, 7u);
        if (sub.y != 6u) continue;
        uint next = fontGsubContext(f, face, table, lookup, sub.x, b, i);
        if (next != 0u) return next;
    }
    return FontShapeNone;
}

/// Substitutes the run's glyphs: every lookup of the default features for `script`, in lookup order, over the run.
public void fontGsub(uint* f, FontFace face, uint4* digests, uint script, inout FontShaped b)
{
    if (face.gsub == 0u) return;
    uint tags[12];
    fontGsubFeatures(tags);
    uint want[8];
    fontOtCollect(f, face.gsub, script, tags, want);
    uint lookups = min(fontOtU16(f, face.gsub + fontOtU16(f, face.gsub + 8u)), 32u * FontShapeLookupWords);
    for (uint l = 0u; l < lookups; l++) {
        if (((want[l >> 5u] >> (l & 31u)) & 1u) == 0u) continue;
        uint lookup = fontOtLookup(f, face.gsub, l);
        uint flag = fontOtU16(f, lookup + 2u);
        uint4 digest = digests[0u + l];
        uint i = 0u;
        while (i < b.count) {
            bool may = fontOtMay(digest, b.info[i] & 0xFFFFu) && !fontOtSkips(f, face, lookup, flag, b.info[i]);
            uint next = !may ? FontShapeNone : fontGsubApply(f, face, face.gsub, lookup, b, i);
            i = next == FontShapeNone ? i + 1u : next;
        }
    }
}
