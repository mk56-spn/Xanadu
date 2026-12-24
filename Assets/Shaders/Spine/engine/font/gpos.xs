module engine.font.gpos;
using engine.font.sfnt;
using engine.font.otl;

// GPOS on the GPU: glyph positioning over a shaped run (engine.font.otl's FontShaped). Lookup types 1 (single), 2 (pair:
// kerning, formats 1 and 2), 4 (mark to base), 5 (mark to ligature, on its last component), 6 (mark to mark) and
// 9 (extension); value records' placements and x advance (device and variation device tables are not read: the
// default instance). Contexts (7, 8) and cursive attachment (3) are passed over. A mark's offset is its anchor's
// against its base's, relative to the base; engine.font.shape turns it relative to the mark's own pen at the end.

/// The GPOS features shaped for horizontal text, as HarfBuzz applies them by default.
public void fontGposFeatures(inout uint tags[12])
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
public uint fontGposApply(uint* f, FontFace face, uint lookup, inout FontShaped b, uint i)
{
    uint g = b.info[i] & 0xFFFFu, own = fontOtU16(f, lookup + 2u), subtables = fontOtU16(f, lookup + 4u);
    for (uint k = 0u; k < subtables; k++) {
        uint2 sub = fontOtSubtable(f, lookup, k, 9u);
        uint st = sub.x, type = sub.y;
        uint format = fontOtU16(f, st);
        uint cov = fontOtFind(f, st + fontOtU16(f, st + 2u), g, false);
        if (cov == FontShapeNone) continue;
        uint vf1 = fontOtU16(f, st + 4u), s1 = fontGposValueSize(vf1);
        if (type == 1u) {
            if (format != 1u && (format != 2u || cov >= fontOtU16(f, st + 6u))) continue;
            fontGposValue(f, b, i, vf1, format == 1u ? st + 6u : st + 8u + s1 * cov);
            return i + 1u;
        }
        bool pair = type == 2u;
        if (!pair && type != 4u && type != 5u && type != 6u) continue;
        uint classes = fontOtU16(f, st + 6u);
        uint marks = st + fontOtU16(f, st + 8u), markClass = 0u;
        if (!pair) {
            if (cov >= fontOtU16(f, marks)) continue;
            markClass = fontOtU16(f, marks + 2u + 4u * cov);
            if (markClass >= classes) continue;
        }

        // The other glyph: a pair's second, the next its lookup doesn't skip; or what a mark goes on, back over marks (and
        // ignorables) to a base or ligature, and for MarkMark, back over what its own flag skips (less the ignore bits) to
        // the mark before. `c2` is its class or coverage.
        uint flag = pair ? own : type == 6u ? own & ~0xEu : 8u;
        uint table = st + (pair ? fontOtU16(f, st + 10u) : vf1);
        uint j = i, c2 = 0u;
        for (;;) {
            j = fontOtStep(f, face, lookup, flag, b, j, 2u, pair ? 1 : -1);
            if (j == FontShapeNone) break;
            if (!pair || format == 2u) c2 = fontOtFind(f, table, b.info[j] & 0xFFFFu, pair);
            // A later glyph of a multiple substitution's sequence is passed over, unless the base covers it.
            if (type != 4u || c2 != FontShapeNone || fontGposAccepts(b, j)) break;
        }
        if (j == FontShapeNone) continue;

        if (pair) {
            uint second = b.info[j] & 0xFFFFu, vf2 = classes, s2 = fontGposValueSize(vf2), record = 0u;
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
                uint c1 = fontOtFind(f, marks, g, true); // where a mark's array is, a pair has its first glyph's classes
                uint n2 = fontOtU16(f, st + 14u);
                if (c1 >= fontOtU16(f, st + 12u) || c2 >= n2) continue;
                record = st + 16u + (s1 + s2) * (c1 * n2 + c2);
            } else continue;
            for (uint q = 0u; q < 2u; q++) fontGposValue(f, b, q == 0u ? i : j, q == 0u ? vf1 : vf2, q == 0u ? record : record + s1);
            return s2 != 0u ? j + 1u : j;
        }

        uint bases = st + fontOtU16(f, st + 10u);
        if ((type == 6u && fontOtClass(b.info[j]) != 3u) || c2 == FontShapeNone || c2 >= fontOtU16(f, bases)) continue;
        // The anchors of its row: a base's in the array itself, a ligature's last component's in a table of its own.
        uint rows = bases, row = c2;
        if (type == 5u) {
            rows = bases + fontOtU16(f, bases + 2u + 2u * c2);
            row = fontOtU16(f, rows) - 1u;
            if (row == 0xFFFFFFFFu) continue;
        }
        uint anchor = fontOtU16(f, rows + 2u + 2u * (classes * row + markClass));
        if (anchor == 0u) continue;
        fontGposAttach(f, b, i, j, marks, cov, rows + anchor);
        return i + 1u;
    }
    return FontShapeNone;
}
