module engine.font.gpos;
using engine.font.sfnt;
using engine.font.otl;

// GPOS on the GPU: glyph positioning over a shaped run (engine.font.otl's FontShaped). Lookup types 1 (single), 2 (pair:
// kerning, formats 1 and 2), 4 (mark to base), 5 (mark to ligature, on its last component), 6 (mark to mark) and
// 9 (extension); value records' placements and x advance (device and variation device tables are not read: the
// default instance). Contexts (7, 8) and cursive attachment (3) are passed over. A mark's offset is its anchor's
// against its base's, relative to the base; engine.font.shape turns it relative to the mark's own pen at the end.

/// The GPOS features shaped for horizontal text, as HarfBuzz applies them by default.
void fontGposFeatures(inout uint tags[12])
{
    tags[0] = 0x6B65726Eu;  // kern
    tags[1] = 0x6D61726Bu;  // mark
    tags[2] = 0x6D6B6D6Bu;  // mkmk
    tags[3] = 0x64697374u;  // dist
    tags[4] = 0x6162766Du;  // abvm
    tags[5] = 0x626C776Du;  // blwm
    for (uint k = 6u; k < 12u; k++) tags[k] = 0u;
}

/// A value record's size in bytes for its format.
uint fontGposValueSize(uint format) { return 2u * countbits(format & 0xFFu); }

/// Adds the value record at `v` (format `format`) to glyph `i`: x and y placement, x advance.
void fontGposValue(uint* f, inout FontShaped b, uint i, uint format, uint v)
{
    uint o = v;
    if ((format & 1u) != 0u) { b.pos[i].y += fontOtI16(f, o); o += 2u; }
    if ((format & 2u) != 0u) { b.pos[i].z += fontOtI16(f, o); o += 2u; }
    if ((format & 4u) != 0u) b.pos[i].x += fontOtI16(f, o);
}

/// Mark `i` placed on glyph `j`: the base's anchor (at `anchor`) less the mark's own, from the MarkArray at `marks`.
void fontGposAttach(uint* f, inout FontShaped b, uint i, uint j, uint marks, uint markIndex, uint anchor)
{
    uint own = marks + fontOtU16(f, marks + 4u + 4u * markIndex);
    b.pos[i].y = fontOtI16(f, anchor + 2u) - fontOtI16(f, own + 2u);
    b.pos[i].z = fontOtI16(f, anchor + 4u) - fontOtI16(f, own + 4u);
    b.pos[i].w = int(j) + 1;
}

/// Whether a mark may go on glyph `j`: not a later glyph of a multiple substitution's sequence (HarfBuzz's accept).
bool fontGposAccepts(inout FontShaped b, uint j)
{
    uint info = b.info[j];
    if ((info & FontInfoMultiplied) == 0u || fontOtComp(info) == 0u || j == 0u) return true;
    uint prev = b.info[j - 1u];
    return fontOtClass(prev) == 3u || (prev & FontInfoMultiplied) == 0u || fontOtComp(info) != fontOtComp(prev) + 1u;
}

/// A positioning lookup at glyph `i`: the place to go on from, FontShapeNone when no subtable applies.
uint fontGposApply(uint* f, FontFace face, uint lookup, inout FontShaped b, uint i)
{
    uint g = b.info[i] & 0xFFFFu;
    for (uint k = 0u; k < fontOtU16(f, lookup + 4u); k++) {
        uint2 sub = fontOtSubtable(f, lookup, k, 9u);
        uint st = sub.x, type = sub.y;
        uint format = fontOtU16(f, st);
        uint cov = fontOtCoverage(f, st + fontOtU16(f, st + 2u), g);
        if (cov == FontShapeNone) continue;
        if (type == 1u) {
            uint vf = fontOtU16(f, st + 4u);
            if (format == 1u) { fontGposValue(f, b, i, vf, st + 6u); return i + 1u; }
            if (format == 2u && cov < fontOtU16(f, st + 6u)) { fontGposValue(f, b, i, vf, st + 8u + fontGposValueSize(vf) * cov); return i + 1u; }
        } else if (type == 2u) {
            uint j = fontOtNext(f, face, lookup, b, i, 2u);
            if (j >= b.count) continue;
            uint second = b.info[j] & 0xFFFFu;
            uint vf1 = fontOtU16(f, st + 4u), vf2 = fontOtU16(f, st + 6u);
            uint s1 = fontGposValueSize(vf1), s2 = fontGposValueSize(vf2);
            uint record = 0u;
            if (format == 1u) {
                if (cov >= fontOtU16(f, st + 8u)) continue;
                uint set = st + fontOtU16(f, st + 10u + 2u * cov);
                uint size = 2u + s1 + s2;
                uint lo = 0u, hi = fontOtU16(f, set);
                while (lo < hi) {
                    uint mid = (lo + hi) >> 1u;
                    uint r = set + 2u + size * mid;
                    uint v = fontOtU16(f, r);
                    if (second < v) hi = mid;
                    else if (second > v) lo = mid + 1u;
                    else { record = r + 2u; break; }
                }
                if (record == 0u) continue;
            } else if (format == 2u) {
                uint c1 = fontOtClassOf(f, st + fontOtU16(f, st + 8u), g);
                uint c2 = fontOtClassOf(f, st + fontOtU16(f, st + 10u), second);
                uint n2 = fontOtU16(f, st + 14u);
                if (c1 >= fontOtU16(f, st + 12u) || c2 >= n2) continue;
                record = st + 16u + (s1 + s2) * (c1 * n2 + c2);
            } else continue;
            fontGposValue(f, b, i, vf1, record);
            fontGposValue(f, b, j, vf2, record + s1);
            return s2 != 0u ? j + 1u : j;
        } else if (type == 4u || type == 5u || type == 6u) {
            uint classes = fontOtU16(f, st + 6u);
            uint marks = st + fontOtU16(f, st + 8u);
            if (cov >= fontOtU16(f, marks)) continue;
            uint markClass = fontOtU16(f, marks + 2u + 4u * cov);
            if (markClass >= classes) continue;
            // The glyph it goes on: back over marks (and ignorables) to a base or ligature; for MarkMark, back over
            // what its own flag skips (less the ignore bits) to the mark before.
            uint flag = type == 6u ? fontOtU16(f, lookup + 2u) & ~0xEu : 8u;
            uint baseCov = st + fontOtU16(f, st + 4u);
            uint j = i;
            bool found = false;
            while (j > 0u && !found) {
                j--;
                uint info = b.info[j];
                if (fontOtPasses(f, face, lookup, flag, info, 2u)) continue;
                // a later glyph of a multiple substitution's sequence is passed over, unless the base covers it
                if (type == 4u && !fontGposAccepts(b, j) && fontOtCoverage(f, baseCov, info & 0xFFFFu) == FontShapeNone) continue;
                found = true;
            }
            if (!found || (type == 6u && fontOtClass(b.info[j]) != 3u)) continue;
            uint c2 = fontOtCoverage(f, baseCov, b.info[j] & 0xFFFFu);
            uint bases = st + fontOtU16(f, st + 10u);
            if (c2 == FontShapeNone || c2 >= fontOtU16(f, bases)) continue;
            uint anchor = 0u;
            if (type == 5u) {
                uint attach = bases + fontOtU16(f, bases + 2u + 2u * c2);
                uint comps = fontOtU16(f, attach);
                if (comps == 0u) continue;
                uint a = fontOtU16(f, attach + 2u + 2u * (classes * (comps - 1u) + markClass));
                anchor = a == 0u ? 0u : attach + a;
            } else {
                uint a = fontOtU16(f, bases + 2u + 2u * (classes * c2 + markClass));
                anchor = a == 0u ? 0u : bases + a;
            }
            if (anchor == 0u) continue;
            fontGposAttach(f, b, i, j, marks, cov, anchor);
            return i + 1u;
        }
    }
    return FontShapeNone;
}

/// Positions the run's glyphs (their advances already in): every lookup of the default features for `script`, in
/// lookup order, over the run.
public void fontGpos(uint* f, FontFace face, uint4* digests, uint script, inout FontShaped b)
{
    if (face.gpos == 0u) return;
    uint tags[12];
    fontGposFeatures(tags);
    uint want[8];
    fontOtCollect(f, face.gpos, script, tags, want);
    uint lookups = min(fontOtU16(f, face.gpos + fontOtU16(f, face.gpos + 8u)), 32u * FontShapeLookupWords);
    for (uint l = 0u; l < lookups; l++) {
        if (((want[l >> 5u] >> (l & 31u)) & 1u) == 0u) continue;
        uint lookup = fontOtLookup(f, face.gpos, l);
        uint flag = fontOtU16(f, lookup + 2u);
        uint4 digest = digests[256u + l];
        uint i = 0u;
        while (i < b.count) {
            bool may = fontOtMay(digest, b.info[i] & 0xFFFFu) && !fontOtSkips(f, face, lookup, flag, b.info[i]);
            uint next = !may ? FontShapeNone : fontGposApply(f, face, lookup, b, i);
            i = next == FontShapeNone ? i + 1u : next;
        }
    }
}
