module engine.rich.layout;
use engine.text;
use engine.input;
use engine.sound;
use engine.rich.rich;
use engine.rich.kept;
use engine.font.sfnt;
use engine.font.fonts;
use engine.font.variations;
use engine.font.outline;
use engine.font.otl;
use engine.font.shape;
use engine.font.runs;
use engine.font.fallback;

// Doll 1 of rich text: the markup read, styled, wrapped and aligned, one thread an entity, into its DynamicMesh.
// A text whose inputs haven't changed since it was laid keeps its glyphs (kept.xs) and only reads them back for the
// pointer and the typewriter. Glyphs are laid at out[scratch + n] while their line is open (x from the line's start, y the baseline's rise, and
// in lineTop until then a shaped glyph's own y offset), a line is placed when it closes (richLine), and at the end
// every glyph goes out three times, one layer after the other, so every background is under every shadow and every
// shadow under every glyph.
//
// The sans face is shaped (engine/font/shape.xs): its text is gathered into runs, a run ending at a tag, a line
// break, a change of script or FontShapeRunMost code points (cut back to its last space), and each run's glyphs then
// go through the same path as the mono strip's characters, a glyph at a time. A ligature is one glyph for its whole
// cluster; a line wraps, and the typewriter reveals, a cluster at a time.

/// The advance in pixels, at `size` to the em, of a font and glyph from fontFallback (0 for FontNone).
float richFallbackAdvance(FontSet fonts, uint2 pick, float size)
{
    if (pick.x == FontNone) return 0.0;
    FontFaces faces = fontFaces(fonts);
    FontFace pf = fontFaceOf(faces, pick.x);
    return float(fontMetrics(fontOf(fonts, pick.x), pf, pick.y).x) * size / float(max(pf.upem, 1u));
}

/// Places glyphs [from, to) as one line: its height from the tallest on it, its alignment and indent, a justified
/// line's spaces stretched. The pointer over a link's glyph names it in `hover`.
void richLine(FrameSlice<RichGlyph> out, uint scratch, uint from, uint to, float content, float4 box, float indent,
    uint align, bool paragraphEnd, float emptySize, float spacing, float2 sans, inout float cursorY, float2 pointer, inout uint hover)
{
    float asc = 0.0, desc = 0.0;
    uint spaces = 0u;
    for (uint k = from; k < to; k++) {
        RichGlyph g = out[scratch + k];
        bool outline = richIsOutline(g.code);
        asc = max(asc, (outline ? sans.x * g.size : richAscent(g.size)) - g.at.y);
        desc = max(desc, (outline ? sans.y * g.size : richDescent(g.size)) + g.at.y);
        if ((g.flags & RichSpace) != 0u && g.at.x < content) spaces++;
    }
    if (to == from) { asc = richAscent(emptySize); desc = richDescent(emptySize); }
    float height = (asc + desc) * spacing;
    float free = max(box.z - indent - content, 0.0);
    float shift = align == 1u ? free * 0.5 : align == 2u ? free : 0.0;
    float extra = (align == 3u && !paragraphEnd && spaces > 0u) ? free / float(spaces) : 0.0;
    float top = box.y + cursorY;
    float baseline = top + (height - asc - desc) * 0.5 + asc;
    uint seen = 0u;
    for (uint k = from; k < to; k++) {
        RichGlyph g = out[scratch + k];
        float x = box.x + indent + shift + g.at.x + extra * float(seen);
        if ((g.flags & RichSpace) != 0u && g.at.x < content) { g.advance += extra; seen++; }
        g.at = float2(x, baseline + g.at.y + g.lineTop);
        g.lineTop = top;
        g.lineHeight = height;
        if (g.link != 0u && all(pointer >= float2(x, top)) && all(pointer < float2(x + g.advance, top + height)))
            hover = g.link;
        out[scratch + k] = g;
    }
    cursorY += height;
}

/// Each frame, each rich text: its clock on, the markup laid (unless it is kept), the pointer's hover and click, the
/// typewriter's tick.
system rich_layout
    after input_ingest, sound_begin, font_settle, font_shape_runs, rich_kept
    each entity e (in RichText t, in DrawRect r, inout RichState s)
{
    s.clock += dt;
    uint cap = min(t.count, RichMostBytes - min(t.first, RichMostBytes));
    bool live = cap != 0u && textFont != 0u;
    uint* bytes = richBytes.slot(0u);

    float2 pointer = float2(-1e9, -1e9);
    bool pressed = false;
    uint input = input_ingest.state[0];
    if (input != 0u && has<Pointer>(input - 1u)) {
        Pointer p = get<Pointer>(input - 1u);
        pointer = p.at;
        pressed = (p.pressed & 1u) != 0u;
    }
    bool inside = all(pointer >= r.rect.xy) && all(pointer < r.rect.xy + r.rect.zw);

    // No `return` past here: an entity system writes its inout columns back only when its body runs to the end.
    uint2 inputs = live ? richKey(bytes, t, r.rect, cap) : uint2(0u, 0u);
    uint n = 0u, hover = 0u, shown = 0u;
    float typeAt = 0.0;
    bool tick = false;
    bool own = has<RichOwnMesh>(e);
    if (live && !own && all(s.laid == inputs) && richKeptWhole(rich_kept.cursor, s.kept)) {
        // kept: last frame's glyphs stand; the pointer and the typewriter are read from them
        n = s.glyphs;
        typeAt = s.typed;
        richKeptRead(rich_kept.glyphs + (s.kept & (RichKeptRows - 1u)), n, s.clock, dt, s.revealed, s.links != 0u,
            pointer, hover, shown, tick);
    } else if (!live) {
        s.laid = uint2(0u, 0u);
        remove DynamicMesh from e;
    } else {
        uint* font = fontSans.slot(0u);
        FontFace face = fontFace(font);
        float2 sans = float2(float(face.ascender), float(-face.descender)) / float(max(face.upem, 1u));
        FrameSlice<RichGlyph> out = frameArena.alloc<RichGlyph>(cap);
        uint scratch = 0u;
        bool missed = false, links = false;
        float revealed = 0.0;

        RichStyle st;
        st.colour = t.colour;
        st.accent = float4(0.0, 0.0, 0.0, 1.0);
        st.back = float4(0.0, 0.0, 0.0, 0.0);
        st.glow = float4(0.0, 0.0, 0.0, 0.0);
        st.shadow = float4(0.0, 0.0, 0.0, 0.0);
        st.motion = float4(4.0, 3.0, 2.0, 3.0);
        st.gradTo = float4(0.0, 0.0, 0.0, -1.0);
        st.size = t.size;
        st.outline = 0.0;
        st.cps = t.cps;
        st.indent = 0.0;
        st.rise = 0.0;
        st.flags = 0u;
        st.link = 0u;
        st.align = t.align;
        st.gradFrom = 0u;
        st.face = t.face;
        st.weight = 400.0;
        st.fx = 0u;
        st.shape = float4(0.0, 0.0, 0.0, 0.0);
        st.inner = float4(0.0, 0.0, 0.0, 0.0);
        st.spanFrom = 0u;
        RichStyle stack[RichDepth];
        uint2 names[RichDepth];
        uint depth = 0u;

        uint lineStart = 0u, lastBreak = 0u;
        float penX = 0.0, inkX = 0.0, breakX = 0.0, breakInk = 0.0, cursorY = 0.0;
        float lineIndent = 0.0;
        uint lineAlign = st.align;
        bool lineOpen = false, hasBreak = false, afterWrap = false;
        // the sans run being laid: its shaped glyphs, the next one, its code points (a cluster names its first)
        FontShaped run;
        run.count = 0u;
        uint runNext = 0u;
        uint runCps[64];
        uint runSrc[64];      // the markup byte each code point starts at
        uint runCpCount = 0u;
        float clusterReveal = 0.0;
        uint i = 0u;
        while (i < cap || runNext < run.count) {
            uint emit = 0u;
            bool newline = false, bullet = false;
            bool shaped = runNext < run.count;
            uint rq = runNext;
            uint source = i;
            if (shaped) {
                runNext++;
                emit = runCps[min(run.cluster[rq], FontShapeRunMost - 1u)];
                source = runSrc[min(run.cluster[rq], FontShapeRunMost - 1u)];
            } else {
                uint c = richByte(bytes, t.first + i);
                i++;
                if (c == 91u) {
                    uint close = i;
                    while (close < cap && richByte(bytes, t.first + close) != 93u && close - i < 64u) close++;
                    if (close < cap && richByte(bytes, t.first + close) == 93u) {
                        uint p = t.first + i, end = t.first + close;
                        i = close + 1u;
                        bool closing = richByte(bytes, p) == 47u;
                        if (closing) p++;
                        uint nameFrom = p;
                        while (p < end && richByte(bytes, p) != 61u && richByte(bytes, p) != 32u) p++;
                        uint2 name = richName(bytes, nameFrom, p - nameFrom);
                        uint valFrom = p, valLen = 0u;
                        if (p < end && richByte(bytes, p) == 61u) {
                            valFrom = ++p;
                            while (p < end && richByte(bytes, p) != 32u) p++;
                            valLen = p - valFrom;
                        }
                        // key=value pairs after the value: up to four
                        uint2 keys[4];
                        uint2 vals[4];
                        uint pairs = 0u;
                        while (p < end && pairs < 4u) {
                            while (p < end && richByte(bytes, p) == 32u) p++;
                            uint kf = p;
                            while (p < end && richByte(bytes, p) != 61u && richByte(bytes, p) != 32u) p++;
                            uint kl = p - kf, vf = p, vl = 0u;
                            if (p < end && richByte(bytes, p) == 61u) {
                                vf = ++p;
                                while (p < end && richByte(bytes, p) != 32u) p++;
                                vl = p - vf;
                            }
                            if (kl > 0u) { keys[pairs] = richName(bytes, kf, kl); vals[pairs] = uint2(vf, vl); pairs++; }
                        }
                        float amp = -1.0, freq = -1.0, width = -1.0, ax = 1e9, ay = 1e9;
                        float4 to = float4(0.0, 0.0, 0.0, -1.0);
                        for (uint k = 0u; k < pairs; k++) {
                            float v = richNumber(bytes, vals[k].x, vals[k].y);
                            if (richIs(keys[k], RichNAmp)) amp = v;
                            else if (richIs(keys[k], RichNFreq)) freq = v;
                            else if (richIs(keys[k], RichNWidth) || richIs(keys[k], RichNSize)) width = v;
                            else if (richIs(keys[k], uint2(0x78u, 0u))) ax = v;
                            else if (richIs(keys[k], uint2(0x79u, 0u))) ay = v;
                            else if (richIs(keys[k], RichNTo)) to = richColour(bytes, vals[k].x, vals[k].y, to);
                        }
                        float value = richNumber(bytes, valFrom, valLen);
                        float4 tint = richColour(bytes, valFrom, valLen, float4(0.0, 0.0, 0.0, -1.0));

                        if (closing) {
                            uint k = depth;
                            while (k > 0u && !richIs(names[k - 1u], name)) k--;
                            if (k > 0u) {
                                if (richIs(name, RichNGradient) && st.gradTo.a >= 0.0 && n > st.gradFrom) {
                                    float span = max(float(n - st.gradFrom - 1u), 1.0);
                                    for (uint q = st.gradFrom; q < n; q++) {
                                        RichGlyph g = out[scratch + q];
                                        g.colour = lerp(st.colour, st.gradTo, float(q - st.gradFrom) / span);
                                        out[scratch + q] = g;
                                    }
                                }
                                if ((richIs(name, RichNMark) || richIs(name, RichNSpoiler)) && n > st.spanFrom) {
                                    RichGlyph g0 = out[scratch + st.spanFrom];
                                    g0.fx |= RichFxStart;
                                    out[scratch + st.spanFrom] = g0;
                                    RichGlyph g1 = out[scratch + n - 1u];
                                    g1.fx |= RichFxEnd;
                                    out[scratch + n - 1u] = g1;
                                }
                                if (richIs(name, RichNRotate) && n > st.spanFrom) {
                                    // a turned span pivots on its middle: each glyph's pen from there
                                    RichGlyph a = out[scratch + st.spanFrom], z = out[scratch + n - 1u];
                                    float middle = (a.at.x + z.at.x + z.advance) * 0.5;
                                    for (uint q = st.spanFrom; q < n; q++) {
                                        RichGlyph g = out[scratch + q];
                                        g.shape.z = g.at.x - middle;
                                        out[scratch + q] = g;
                                    }
                                }
                                st = stack[k - 1u];
                                depth = k - 1u;
                            }
                            continue;
                        }
                        // tags that print or move the pen, and push nothing
                        if (richIs(name, RichNLb)) emit = 91u;
                        else if (richIs(name, RichNRb)) emit = 93u;
                        else if (richIs(name, RichNBr)) newline = true;
                        else if (richIs(name, RichNBullet)) { emit = RichIconBase; bullet = true; }
                        else if (richIs(name, RichNIcon)) emit = richIcon(richName(bytes, valFrom, valLen));
                        else if (richIs(name, RichNWait)) { typeAt += value; continue; }
                        else {
                            if (depth < RichDepth) { stack[depth] = st; names[depth] = name; depth++; }
                            if (richIs(name, RichNB)) { st.flags |= RichBold; st.weight = max(st.weight, 700.0); }
                            else if (richIs(name, RichNFont)) { uint2 which = richName(bytes, valFrom, valLen); st.face = richIs(which, RichNSans) ? 1u : richIs(which, RichNMono) ? 0u : richIs(which, RichNCode) ? 2u : st.face; }
                            else if (richIs(name, RichNWeight)) st.weight = clamp(value, 1.0, 1000.0);
                            else if (richIs(name, RichNI)) st.flags |= RichItalic;
                            else if (richIs(name, RichNU)) st.flags |= RichUnder;
                            else if (richIs(name, RichNS)) st.flags |= RichStrike;
                            else if (richIs(name, RichNColor) || richIs(name, RichNColour)) st.colour = tint.a >= 0.0 ? tint : st.colour;
                            else if (richIs(name, RichNSize)) st.size = valLen > 0u ? value : st.size;
                            else if (richIs(name, RichNOutline)) { st.accent = tint.a >= 0.0 ? tint : float4(0.0, 0.0, 0.0, 1.0); st.outline = width > 0.0 ? width : 0.1; }
                            else if (richIs(name, RichNShadow)) { st.shadow = tint.a >= 0.0 ? tint : float4(0.0, 0.0, 0.0, 0.7); st.motion.zw = float2(ax < 1e8 ? ax : 3.0, ay < 1e8 ? ay : 4.0); }
                            else if (richIs(name, RichNGlow)) st.glow = tint.a >= 0.0 ? tint : st.colour;
                            else if (richIs(name, RichNNeon)) { st.glow = tint.a >= 0.0 ? tint : st.colour; st.flags |= RichNeon; }
                            else if (richIs(name, RichNBg)) st.back = tint.a >= 0.0 ? tint : float4(1.0, 1.0, 1.0, 0.15);
                            else if (richIs(name, RichNGradient)) { st.gradTo = to.a >= 0.0 ? to : float4(st.colour.rgb * 0.3, st.colour.a); if (tint.a >= 0.0) st.colour = tint; st.gradFrom = n; }
                            else if (richIs(name, RichNRainbow)) st.flags |= RichRainbow;
                            else if (richIs(name, RichNShimmer)) st.flags |= RichShimmer;
                            else if (richIs(name, RichNGlitch)) st.flags |= RichGlitch;
                            else if (richIs(name, RichNWave)) st.flags |= RichWave;
                            else if (richIs(name, RichNShake)) st.flags |= RichShake;
                            else if (richIs(name, RichNTornado)) st.flags |= RichTornado;
                            else if (richIs(name, RichNPulse)) st.flags |= RichPulse;
                            else if (richIs(name, RichNSwing)) st.flags |= RichSwing;
                            else if (richIs(name, RichNBounce)) st.flags |= RichBounce;
                            else if (richIs(name, RichNSpin)) st.flags |= RichSpin;
                            else if (richIs(name, RichNFire)) st.fx |= RichFxFire;
                            else if (richIs(name, RichNChrome) || richIs(name, RichNMetal)) { st.fx |= RichFxChrome; if (tint.a >= 0.0) st.colour = tint; }
                            else if (richIs(name, RichNEmboss)) { st.fx |= RichFxEmboss; if (tint.a >= 0.0) st.colour = tint; }
                            else if (richIs(name, RichNInner)) { st.fx |= RichFxInner; st.inner = tint.a >= 0.0 ? tint : float4(0.0, 0.0, 0.0, 0.75); st.motion.zw = float2(ax < 1e8 ? ax : 3.0, ay < 1e8 ? ay : 4.0); }
                            else if (richIs(name, RichNHologram) || richIs(name, RichNHolo)) { st.fx |= RichFxHolo; st.glow = tint.a >= 0.0 ? float4(tint.rgb, tint.a * 0.45) : float4(0.3, 0.85, 1.0, 0.45); }
                            else if (richIs(name, RichNMark)) { st.fx |= RichFxMark; st.back = tint.a >= 0.0 ? tint : float4(1.0, 0.86, 0.1, 0.55); st.spanFrom = n; }
                            else if (richIs(name, RichNSpoiler)) { st.fx |= RichFxSpoiler; st.link = RichSpoilerBase + n; st.spanFrom = n; }
                            else if (richIs(name, RichNBlink)) st.fx |= RichFxBlink;
                            else if (richIs(name, RichNCursor)) st.fx |= RichFxCursor;
                            else if (richIs(name, RichNRotate)) { st.shape.x = value * 0.0174533; st.spanFrom = n; }
                            else if (richIs(name, RichNSkew)) st.shape.y = valLen > 0u ? value : 0.25;
                            else if (richIs(name, RichNSup)) { st.rise -= st.size * 0.42; st.size *= 0.62; }
                            else if (richIs(name, RichNSub)) { st.rise += st.size * 0.18; st.size *= 0.62; }
                            else if (richIs(name, RichNLink) || richIs(name, RichNUrl)) { st.link = max(uint(value), 1u); st.colour = float4(0.45, 0.78, 1.0, 1.0); }
                            else if (richIs(name, RichNLeft)) st.align = 0u;
                            else if (richIs(name, RichNCenter)) st.align = 1u;
                            else if (richIs(name, RichNRight)) st.align = 2u;
                            else if (richIs(name, RichNJustify)) st.align = 3u;
                            else if (richIs(name, RichNIndent)) st.indent += valLen > 0u ? value : st.size * 1.5;
                            else if (richIs(name, RichNSpeed)) st.cps = value;
                            else if (richIs(name, RichNReveal)) {
                                uint2 how = richName(bytes, valFrom, valLen);
                                uint mode = richIs(how, RichNDrop) ? 1u : richIs(how, RichNFade) ? 2u : richIs(how, RichNType) ? 3u
                                    : richIs(how, RichNDissolve) ? 4u : richIs(how, RichNBurn) ? 5u : richIs(how, RichNJelly) ? 6u : 0u;
                                st.flags = (st.flags & ~(RichRevealMask << RichRevealShift)) | (mode << RichRevealShift);
                            }
                            if (amp >= 0.0) st.motion.x = amp;
                            if (freq >= 0.0) st.motion.y = freq;
                            continue;
                        }
                        if (emit == 0u && !newline) continue;
                    } else emit = c;
                } else if (c == 10u) newline = true;
                else if (c == 13u) continue;
                else if (c >= 0x80u) {
                    uint2 cp = fontUtf8(bytes, t.first + i - 1u, t.first + cap);
                    i += cp.y - 1u;
                    emit = cp.x;
                } else emit = c < 32u ? 63u : c;

                // the sans face: this code point and the text after it, shaped as one run, its glyphs laid from the next turn
                if (st.face == 1u && emit != 0u && !bullet && emit < RichIconBase) {
                    fontShapeClear(run);
                    fontShapeAdd(run, emit);
                    runCps[0] = emit;
                    runSrc[0] = source;
                    uint script = fontShapeScript(emit);
                    uint end = c == 91u ? cap : i;      // a [lb] or [rb] is a run of its own
                    uint spaceEnd = 0u, spaceCount = 0u;
                    while (end < cap && run.count < FontShapeRunMost) {
                        uint b0 = richByte(bytes, t.first + end);
                        if (b0 == 91u || b0 == 10u || b0 == 13u) break;
                        uint2 cp = b0 >= 0x80u ? fontUtf8(bytes, t.first + end, t.first + cap) : uint2(b0 < 32u ? 63u : b0, 1u);
                        uint sc = fontShapeScript(cp.x);
                        if (sc != 0u && script != 0u && sc != script) break;
                        script = max(script, sc);
                        runCps[run.count] = cp.x;
                        runSrc[run.count] = end;
                        fontShapeAdd(run, cp.x);
                        end += cp.y;
                        if (cp.x == 32u) { spaceEnd = end; spaceCount = run.count; }
                    }
                    // a run the cap cut mid-word ends at its last space instead, so no word is shaped in two halves
                    if (c != 91u) {
                        bool more = end < cap && richByte(bytes, t.first + end) != 91u && richByte(bytes, t.first + end) != 10u;
                        if (run.count == FontShapeRunMost && more && spaceCount > 0u && runCps[run.count - 1u] != 32u) {
                            run.count = spaceCount;
                            end = spaceEnd;
                        }
                        i = end;
                    }
                    runCpCount = run.count;
                    fontShapeKept(font, face, fontCoords(font, face, st.weight), st.weight, font_shape_digests.digests,
                        font_shape_runs.keys, font_shape_runs.stamps, font_shape_runs.data, font_shape_runs.frame, run);
                    runNext = 0u;
                    continue;
                }
            }

            if (newline) {
                richLine(out, scratch, lineStart, n, inkX, r.rect, lineIndent, lineAlign, true, st.size, t.spacing, sans, cursorY, pointer, hover);
                lineStart = n; penX = 0.0; inkX = 0.0; hasBreak = false; lineOpen = false; afterWrap = false;
                continue;
            }
            // a shaped glyph: the first and last of its cluster (a line wraps and the typewriter steps only between
            // clusters), its advance and offset in pixels
            bool first = !shaped || rq == 0u || run.cluster[rq - 1u] != run.cluster[rq];
            bool last = !shaped || rq + 1u >= run.count || run.cluster[rq + 1u] != run.cluster[rq];
            bool space = emit == 32u && first;
            if (space && afterWrap && n == lineStart) continue;
            if (!lineOpen) { lineOpen = true; lineIndent = st.indent; lineAlign = st.align; }
            uint code = emit;
            float adv;
            float2 offset = float2(0.0, 0.0);
            if (shaped) {
                float unit = st.size / float(max(face.upem, 1u));
                int4 p = run.pos[rq];
                adv = float(p.x) * unit;
                offset = float2(float(p.y), -float(p.z)) * unit;
                bool blank = space || (run.info[rq] & FontInfoIgnorable) != 0u;
                uint key = fontKey(FontSans, run.info[rq] & 0xFFFFu, st.weight);
                if (!blank && (run.info[rq] & 0xFFFFu) == 0u) {
                    // Sans has no glyph for it: the next engine font that has one draws it, at its own advance
                    uint ci = run.cluster[rq];
                    uint next = ci + 1u < runCpCount ? runCps[min(ci + 1u, FontShapeRunMost - 1u)] : 0u;
                    FontSet fonts = fontSet(font, fontSymbols2.slot(0u), fontEmoji.slot(0u), fontMono.slot(0u));
                    uint2 pick = fontFallback(fonts, fontFaces(fonts), emit, next);
                    float picked = richFallbackAdvance(fonts, pick, st.size);
                    blank = pick.x == FontNone;
                    if (blank) adv = 0.0;
                    if (!blank && pick.x != FontSans) { key = fontKey(pick.x, pick.y, 0.0); adv = picked; offset = float2(0.0, 0.0); }
                }
                uint slot = blank ? 0xFFFFu : fontSlotOf(font_cache.keys, font_cache.queue, key);
                missed = missed || slot == FontNoSlot;
                code = RichOutline | min(slot, 0xFFFFu);
            } else if (emit < RichIconBase && !bullet && (emit > 126u || st.face == 2u)) {
                // past the mono strip, or the code face: a real font's outline, unshaped, a code point a glyph
                FontSet fonts = fontSet(font, fontSymbols2.slot(0u), fontEmoji.slot(0u), fontMono.slot(0u));
                FontFaces faces = fontFaces(fonts);
                uint gid = st.face == 2u ? fontGlyph(fonts.mono, faces.mono, emit) : 0u;
                uint2 pick = gid != 0u ? uint2(FontMono, gid) : fontFallback(fonts, faces, emit, 0u);
                if (pick.x == FontNone) continue;
                adv = richFallbackAdvance(fonts, pick, st.size);
                bool blank = space || fontGlyphData(fontOf(fonts, pick.x), fontFaceOf(faces, pick.x), pick.y).y == 0u;
                uint slot = blank ? 0xFFFFu : fontSlotOf(font_cache.keys, font_cache.queue, fontKey(pick.x, pick.y, pick.x == FontSans ? st.weight : 0.0));
                missed = missed || slot == FontNoSlot;
                code = RichOutline | min(slot, 0xFFFFu);
            } else {
                adv = richAdvance(st.size, code);
            }
            if (!space && !bullet && first && penX > 0.0 && penX + adv > r.rect.z - lineIndent) {
                if (hasBreak && lastBreak > lineStart) {
                    richLine(out, scratch, lineStart, lastBreak, breakInk, r.rect, lineIndent, lineAlign, false, st.size, t.spacing, sans, cursorY, pointer, hover);
                    for (uint k = lastBreak; k < n; k++) {
                        RichGlyph g = out[scratch + k];
                        g.at.x -= breakX;
                        out[scratch + k] = g;
                    }
                    penX -= breakX; inkX -= breakX; lineStart = lastBreak;
                } else {
                    richLine(out, scratch, lineStart, n, inkX, r.rect, lineIndent, lineAlign, false, st.size, t.spacing, sans, cursorY, pointer, hover);
                    penX = 0.0; inkX = 0.0; lineStart = n;
                }
                hasBreak = false;
                afterWrap = true;
            }

            if (first) clusterReveal = typeAt;
            float revealAt = clusterReveal;
            if (!space && st.cps > 0.0 && first) {
                typeAt += 1.0 / st.cps;
                if (emit == 46u || emit == 33u || emit == 63u) typeAt += 6.0 / st.cps;
                else if (emit == 44u || emit == 59u || emit == 58u) typeAt += 2.5 / st.cps;
            }
            RichGlyph g;
            g.at = float2(bullet ? -st.size * 0.8 : penX + offset.x, st.rise);
            g.size = st.size;
            g.code = code;
            g.lineTop = offset.y;
            g.lineHeight = 0.0;
            g.advance = bullet ? st.size * 0.6 : adv;
            g.index = n;
            g.flags = st.flags | (space ? RichSpace : 0u);
            g.link = st.link;
            g.revealAt = revealAt;
            g.outline = st.outline;
            g.colour = st.colour;
            g.accent = st.accent;
            g.back = st.back;
            g.glow = st.glow;
            g.shadow = st.shadow;
            g.motion = st.motion;
            g.source = source;
            g.fx = st.fx;
            g.shape = st.shape;
            g.inner = st.inner;
            float reveal = s.clock - revealAt;
            if (reveal >= 0.0) shown++;
            if (!space && reveal >= 0.0 && reveal < dt) tick = true;
            revealed = max(revealed, revealAt);
            links = links || st.link != 0u;
            if (n < cap) { out[scratch + n] = g; n++; }
            if (bullet) continue;
            penX += adv;
            if (!space) { inkX = penX; afterWrap = false; }
            if (last && (emit == 32u || emit == 45u)) { hasBreak = true; lastBreak = n; breakX = penX; breakInk = emit == 32u ? inkX : penX; }
        }
        if (lineOpen || n > lineStart)
            richLine(out, scratch, lineStart, n, inkX, r.rect, lineIndent, lineAlign, true, st.size, t.spacing, sans, cursorY, pointer, hover);

        // the three copies into the ring, kept while the hash holds; into the frame arena when the ring can't take them
        uint start;
        bool kept = !own && richKeptClaim(rich_kept.cursor, 3u * n, start);
        FrameSlice<RichGlyph> mesh = kept ? richKeptSlice(rich_kept.glyphs, start, 3u * n) : frameArena.alloc<RichGlyph>(3u * n + (own ? 1u : 0u));
        for (uint k = 0u; k < n; k++) {
            RichGlyph g = out[scratch + k];
            uint keep = g.flags & ~(3u << RichLayerShift);
            g.flags = keep;
            mesh[k] = g;
            g.flags = keep | (1u << RichLayerShift);
            mesh[n + k] = g;
            g.flags = keep | (2u << RichLayerShift);
            mesh[2u * n + k] = g;
        }
        s.laid = (kept || n == 0u) && !missed ? inputs : uint2(0u, 0u);
        s.kept = start;
        s.links = links ? 1u : 0u;
        s.typed = typeAt;
        s.revealed = revealed;
        s.height = cursorY;
        if (n == 0u) {
            remove DynamicMesh from e;
        } else {
            add DynamicMesh(mesh) to e;
        }
    }

    if (pressed && inside) {
        if (shown < n) s.clock = max(s.clock, typeAt);
        else if (hover != 0u) { s.clicked = hover; s.clickedAt = s.clock; }
    }
    s.hover = hover;
    s.glyphs = n;
    s.shown = shown;
    s.typing = shown < n ? 1u : 0u;
    if (tick && t.voice != 0u)
        soundPlay(t.voice - 1u, 0.3, 0.92 + 0.16 * richHash(shown, e.id));
}
