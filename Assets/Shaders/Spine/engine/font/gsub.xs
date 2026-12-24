module engine.font.gsub;
using engine.font.sfnt;
using engine.font.otl;

// GSUB on the GPU: glyph substitution over a run (engine.font.otl's FontShaped). Lookup types 1 (single), 2 (multiple),
// 3 (alternate: the first), 4 (ligature), 6 (chaining context, formats 1..3) and 7 (extension). Every lookup of the
// wanted features runs over the whole run in lookup-index order, as HarfBuzz does. A chaining context's nested
// lookups must be of types 1..4 (Slang has no recursion; a nested context is passed over). Ligatures and contexts are
// matched by the same code, called once (engine.font.otl says why).

/// The GSUB features shaped for horizontal text, as HarfBuzz applies them by default (fractions aside).
public void fontGsubFeatures(inout uint tags[12])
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

// What a rule's items are: a glyph each, a class, or a Coverage table from the subtable.
const uint FontByGlyph = 0u, FontByClass = 1u, FontByCoverage = 2u;

/// A ligature's or a chaining context's rule: where its input (from its second glyph), backtrack and lookahead are, how
/// many of each (the input's first glyph counted), and what they are.
struct FontRule {
    uint3 items, counts;
    uint3 classes;          // the ClassDefs of the three, by class
    uint subtable;          // what its coverages are from
    uint by;
};

/// The chaining context that matched: its lookup records (0 for none), and how many glyphs its input has.
struct FontMatched { uint records, inputs; };

/// Whether a rule matches at glyph `i`; where its input is, in `at` from `first`.
bool fontGsubMatches(uint* f, FontFace face, uint lookup, uint flag, inout FontShaped b, uint i, FontRule rule, uint first, inout uint at[32])
{
    at[first] = i;
    for (uint part = 0u; part < 3u; part++) {
        bool input = part == 0u;
        uint p = part == 2u ? at[first + rule.counts.x - 1u] : i;
        for (uint c = input ? 1u : 0u; c < rule.counts[part]; c++) {
            p = fontOtStep(f, face, lookup, flag, b, p, input ? 0u : 1u, part == 1u ? -1 : 1);
            if (p == FontShapeNone) return false;
            uint g = b.info[p] & 0xFFFFu, asked = fontOtU16(f, rule.items[part] + 2u * (input ? c - 1u : c));
            bool classes = rule.by == FontByClass;
            uint found = rule.by == FontByGlyph ? g : fontOtFind(f, classes ? rule.classes[part] : rule.subtable + asked, g, classes);
            if (rule.by == FontByCoverage ? found == FontShapeNone : found != asked) return false;
            if (input) at[first + c] = p;
        }
    }
    return true;
}

/// Lookup `lookup` at glyph `i`: the place to go on from (after what it replaced), FontShapeNone when no subtable applies.
/// A chaining context that matches replaces nothing yet: `matched` has its records, and `at` its input. `inside` one, there
/// are no more contexts.
uint fontGsubOne(uint* f, FontFace face, uint lookup, inout FontShaped b, uint i, bool inside, inout uint at[32], inout FontMatched matched)
{
    uint g = b.info[i] & 0xFFFFu, flag = fontOtU16(f, lookup + 2u), subtables = fontOtU16(f, lookup + 4u);
    // What the glyph becomes: `count` glyphs, listed at `list`, or `one`.
    uint list = 0u, one = 0u, count = 0u, next = i + 1u;
    for (uint k = 0u; k < subtables && count == 0u; k++) {
        uint2 sub = fontOtSubtable(f, lookup, k, 7u);
        uint st = sub.x, type = sub.y, format = fontOtU16(f, st);
        bool context = type == 6u;
        if (context && (inside || format == 0u || format > 3u)) continue;
        bool covers = context && format == 3u;
        uint covered = st + 2u;
        if (covers) covered = st + 6u + 2u * fontOtU16(f, st + 2u);
        uint cov = fontOtFind(f, st + fontOtU16(f, covered), g, false);
        if (cov == FontShapeNone) continue;
        if (type == 1u) {
            if (format == 1u) { list = 0u; one = uint(int(g) + fontOtI16(f, st + 4u)) & 0xFFFFu; count = 1u; }
            else if (format == 2u && cov < fontOtU16(f, st + 4u)) { list = st + 6u + 2u * cov; count = 1u; }
            continue;
        }
        if (type == 2u || type == 3u) {
            if (format != 1u || cov >= fontOtU16(f, st + 4u)) continue;
            uint seq = st + fontOtU16(f, st + 6u + 2u * cov);
            uint n = fontOtU16(f, seq);
            list = seq + 2u;
            if (type == 3u) { count = min(n, 1u); continue; }
            if (n == 0u) { fontOtDelete(b, i); return i; }
            if (!fontOtInsert(b, i, n - 1u)) return FontShapeNone;
            for (uint q = 0u; q < n; q++) b.info[i + q] = (b.info[i + q] & ~(15u << 22u)) | FontInfoMultiplied | (min(q, 15u) << 22u);
            count = n;
            next = i + n;
            continue;
        }
        if (type != 4u && !context) continue;

        // The rules that start at this glyph: its ligatures, its context's, or the one a format 3 context is.
        FontRule rule = {};
        rule.subtable = st;
        rule.by = !context ? FontByGlyph : format == 1u ? FontByGlyph : format == 2u ? FontByClass : FontByCoverage;
        uint sets = st + 4u, set = cov, rules = 0u, many = 1u;
        if (!covers) {
            if (!context && format != 1u) continue;
            if (rule.by == FontByClass) {
                rule.classes = uint3(fontOtAt(f, st, st + 6u), fontOtAt(f, st, st + 4u), fontOtAt(f, st, st + 8u));
                set = fontOtFind(f, rule.classes.x, g, true);
                sets = st + 10u;
            }
            if (set >= fontOtU16(f, sets)) continue;
            uint from = fontOtU16(f, sets + 2u + 2u * set);
            if (from == 0u) continue;
            rules = st + from;
            many = fontOtU16(f, rules);
        }
        for (uint r = 0u; r < many; r++) {
            uint at0 = covers ? st + 2u : rules + fontOtU16(f, rules + 2u + 2u * r);
            uint backs = context ? fontOtU16(f, at0) : 0u;
            uint input = context ? at0 + 2u + 2u * backs : at0 + 2u;
            uint inputs = fontOtU16(f, input);
            if (inputs == 0u || inputs > FontShapeContextMost) continue;
            // A format 3 input has its first glyph's coverage too, which was read.
            uint past = covers ? 2u : 0u, ahead = input + 2u * inputs + past;
            uint aheads = context ? fontOtU16(f, ahead) : 0u;
            rule.items = uint3(input + 2u + past, at0 + 2u, ahead + 2u);
            rule.counts = uint3(inputs, backs, aheads);
            uint first = inside ? FontShapeContextMost : 0u;
            if (!fontGsubMatches(f, face, lookup, flag, b, i, rule, first, at)) continue;
            if (context) {
                matched.records = ahead + 2u + 2u * aheads;
                matched.inputs = inputs;
                return next;
            }
            uint last = at[first + inputs - 1u];
            fontOtMerge(b, i, last + 1u);
            b.info[i] &= ~(FontInfoMultiplied | (15u << 22u));
            for (uint c = inputs - 1u; c > 0u; c--) fontOtRemove(b, at[first + c]);
            list = at0;
            count = 1u;
            next = last + 2u - inputs;
            break;
        }
    }
    for (uint q = 0u; q < count; q++) fontOtSet(f, face, b, i + q, list == 0u ? one : fontOtU16(f, list + 2u * q));
    return count == 0u ? FontShapeNone : next;
}

/// Lookup `lookup` of the GSUB table at `table` applied at glyph `i`: the place to go on from, FontShapeNone when no
/// subtable applies. A chaining context's own lookups follow it, each at its input glyph, by the same call.
public uint fontGsubApply(uint* f, FontFace face, uint table, uint lookup, inout FontShaped b, uint i)
{
    uint at[32];
    FontMatched matched = {};
    uint now = lookup, place = i, record = 0u, lookups = fontOtU16(f, table + fontOtU16(f, table + 8u));
    int idx = 0, end = 0, count = 0;
    bool inside = false;
    for (;;) {
        int before = int(b.count);
        uint next = fontGsubOne(f, face, now, b, place, inside, at, matched);
        if (!inside) {
            if (matched.records == 0u) return next;
            inside = true;
            count = int(matched.inputs);
            end = int(at[matched.inputs - 1u]) + 1;
        } else if (int(b.count) != before && next != FontShapeNone) {
            // One that grows or shrinks the run moves the input after it (HarfBuzz's apply_lookup).
            int delta = int(b.count) - before, pos = int(place);
            end += delta;
            if (end < pos) { delta += pos - end; end = pos; }
            int after = idx + 1;
            if (delta > 0) {
                if (delta + count > int(FontShapeContextMost)) break;
                for (int q = count - 1; q >= after; q--) at[q + delta] = at[q];
            } else {
                delta = max(delta, after - count);
                after -= delta;
                for (int q = after; q < count; q++) at[q + delta] = at[q];
            }
            after += delta;
            count += delta;
            for (int q = idx + 1; q < after; q++) at[q] = at[q - 1] + 1u;
            for (int q = after; q < count; q++) at[q] = uint(int(at[q]) + delta);
        }
        bool found = false;
        while (!found && record < fontOtU16(f, matched.records)) {
            uint r = matched.records + 2u + 4u * record;
            record++;
            idx = int(fontOtU16(f, r));
            uint index = fontOtU16(f, r + 2u);
            if (idx >= count || index >= lookups || at[idx] >= b.count) continue;
            place = at[idx];
            now = fontOtLookup(f, table, index);
            found = true;
        }
        if (!found) break;
    }
    return uint(max(end, int(i) + 1));
}
