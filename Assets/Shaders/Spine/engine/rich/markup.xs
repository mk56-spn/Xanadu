module engine.rich.markup;
using engine.rich.glyphs;
using engine.rich.dispatch;

// BBCode-like markup parser. Built-in layout/style tags are handled here; everything else is looked up in the
// generated effect dispatch table (engine.rich.dispatch). An unknown tag names its span (used by Phase D reactions).

const uint TagB = 0xE70C2DE5;  // b
const uint TagI = 0xEC0C35C4;  // i
const uint TagU = 0xF00C3C10;  // u
const uint TagS = 0xF60C4582;  // s
const uint TagColor = 0x3D7E6258;  // color
const uint TagColour = 0x0205E0FD;  // colour
const uint TagSize = 0x23A0D95C;  // size
const uint TagOutline = 0x361AD8BD;  // outline
const uint TagShadow = 0x3A43C561;  // shadow
const uint TagGlow = 0x6A3827BC;  // glow
const uint TagBg = 0x3A2BA3A6;  // bg
const uint TagSup = 0xCA4E1CBF;  // sup
const uint TagSub = 0xDC4E3915;  // sub
const uint TagLink = 0x0DDB0669;  // link
const uint TagCenter = 0x058C4484;  // center
const uint TagRight = 0x78E32DE5;  // right
const uint TagLeft = 0x124AEC70;  // left
const uint TagJustify = 0xAC1B6F0F;  // justify
const uint TagIndent = 0x16FF7DBB;  // indent
const uint TagSpeed = 0x7B80C780;  // speed
const uint TagWait = 0x892E4CA0;  // wait
const uint TagReveal = 0x758F29D0;  // reveal
const uint TagGradient = 0x9CF0B2A5;  // gradient
const uint TagFont = 0x274E1290;  // font
const uint TagCode = 0xF9316CF4;  // code
const uint TagWeight = 0x50A09EB9;  // weight
const uint TagLb = 0x4731C84B;  // lb
const uint TagRb = 0x5F548055;  // rb
const uint TagBr = 0x4F2BC4B5;  // br
const uint TagBullet = 0x2F0C9F3D;  // *
const uint TagSpoiler = 0x91A4F059;  // spoiler
const uint TagCursor = 0xE336320F;  // cursor
const uint TagWidth = 0x95876E1F;  // width
const uint TagX = 0xFD0C5087;  // x
const uint TagY = 0xFC0C4EF4;  // y
const uint TagTo = 0x42454824;  // to
const uint TagSans = 0xB3147012;  // sans
const uint TagRed = 0x40F480DC;  // red
const uint TagGreen = 0x011DECBC;  // green
const uint TagBlue = 0x82FBF5CD;  // blue
const uint TagYellow = 0x05BF6449;  // yellow
const uint TagCyan = 0x4961533A;  // cyan
const uint TagMagenta = 0x63E629E8;  // magenta
const uint TagWhite = 0xDE020766;  // white
const uint TagBlack = 0x568F4BA4;  // black
const uint TagOrange = 0x45B473EB;  // orange
const uint TagPink = 0x225E036D;  // pink
const uint TagPurple = 0x9A6E02FF;  // purple
const uint TagGold = 0xEC66D793;  // gold
const uint TagGray = 0xBA9AB39A;  // gray
const uint TagLime = 0x07E34BBC;  // lime
const uint TagSky = 0xCD2B8F36;  // sky
const uint TagMint = 0x6F89D619;  // mint
const uint TagGrey = 0xB29019A6;  // grey
const uint TagCoral = 0x6D9B9752;  // coral

public const uint MarkupDepth = 16;

public uint markupByte(uint* words, uint i) { return (words[i >> 2] >> ((i & 3) * 8)) & 0xFF; }

public uint nameHash(uint* words, uint from, uint count)
{
    uint h = 0x811C9DC5;
    for (uint k = 0; k < min(count, 32); k++) {
        uint c = markupByte(words, from + k);
        if (c >= 'A' && c <= 'Z') c += 32;
        h = (h ^ c) * 16777619;
    }
    return h;
}

uint hexDigit(uint c)
{
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    if (c >= 'A' && c <= 'F') return c - 'A' + 10;
    return 0;
}

float markupNumber(uint* words, uint from, uint count)
{
    float v = 0, scale = 1, sign = 1;
    bool point = false;
    for (uint k = 0; k < count; k++) {
        uint c = markupByte(words, from + k);
        if (c == '-') sign = -1;
        else if (c == '.') point = true;
        else if (c >= '0' && c <= '9') {
            if (point) { scale *= 0.1; v += float(c - '0') * scale; }
            else v = v * 10 + float(c - '0');
        }
    }
    return v * sign;
}

float4 namedColour(uint name)
{
    switch (name) {
        case TagRed: return float4(1, 0.27, 0.27, 1);
        case TagGreen: return float4(0.3, 0.9, 0.4, 1);
        case TagBlue: return float4(0.3, 0.5, 1, 1);
        case TagYellow: return float4(1, 0.92, 0.3, 1);
        case TagCyan: return float4(0.3, 0.95, 1, 1);
        case TagMagenta: return float4(1, 0.3, 0.9, 1);
        case TagWhite: return float4(1, 1, 1, 1);
        case TagBlack: return float4(0, 0, 0, 1);
        case TagOrange: return float4(1, 0.6, 0.2, 1);
        case TagPink: return float4(1, 0.55, 0.75, 1);
        case TagPurple: return float4(0.65, 0.4, 1, 1);
        case TagGold: return float4(1, 0.8, 0.25, 1);
        case TagGray:
        case TagGrey: return float4(0.6, 0.62, 0.66, 1);
        case TagLime: return float4(0.7, 1, 0.3, 1);
        case TagSky: return float4(0.45, 0.78, 1, 1);
        case TagMint: return float4(0.5, 1, 0.8, 1);
        case TagCoral: return float4(1, 0.5, 0.42, 1);
        default: return float4(0, 0, 0, -1);
    }
}

float4 markupColour(uint* words, uint from, uint count)
{
    float4 none = float4(0, 0, 0, -1);
    if (count == 0) return none;
    if (markupByte(words, from) != '#') return namedColour(nameHash(words, from, count));
    uint d = count - 1;
    float4 c = float4(0, 0, 0, 1);
    if (d == 3 || d == 4) {
        for (uint k = 0; k < d; k++) c[k] = float(hexDigit(markupByte(words, from + 1 + k))) / 15.0;
        return c;
    }
    if (d == 6 || d == 8) {
        for (uint k = 0; k < d / 2; k++)
            c[k] = float(hexDigit(markupByte(words, from + 1 + 2 * k)) * 16 + hexDigit(markupByte(words, from + 2 + 2 * k))) / 255.0;
        return c;
    }
    return none;
}

public struct MarkupTag {
    uint name;
    bool closing;
    uint word;
    uint valueFrom;
    uint valueLength;
    float value;
    float4 tint;
    float width;
    float2 at;
    float4 to;
    uint end;
    uint pairKeys[6];
    uint pairFrom[6];
    uint pairLen[6];
    uint pairCount;
};

public bool readTag(uint* words, uint open, uint length, out MarkupTag tag)
{
    tag = {};
    uint p = open + 1, close = p;
    while (close < length && close - p < 64 && markupByte(words, close) != ']') close++;
    if (close >= length || markupByte(words, close) != ']') return false;
    tag.end = close + 1;
    tag.closing = p < close && markupByte(words, p) == '/';
    if (tag.closing) p++;
    uint from = p;
    while (p < close && markupByte(words, p) != '=' && markupByte(words, p) != ' ') p++;
    tag.name = nameHash(words, from, p - from);
    uint valueFrom = p;
    if (p < close && markupByte(words, p) == '=') {
        valueFrom = ++p;
        while (p < close && markupByte(words, p) != ' ') p++;
        tag.valueLength = p - valueFrom;
    }
    tag.valueFrom = valueFrom;
    tag.word = nameHash(words, valueFrom, tag.valueLength);
    tag.value = markupNumber(words, valueFrom, tag.valueLength);
    tag.tint = markupColour(words, valueFrom, tag.valueLength);
    tag.width = -1;
    tag.at = float2(1e9, 1e9);
    tag.to = float4(0, 0, 0, -1);
    tag.pairCount = 0;
    for (uint pair = 0; pair < 6 && p < close; pair++) {
        while (p < close && markupByte(words, p) == ' ') p++;
        if (p >= close) break;
        uint keyFrom = p;
        while (p < close && markupByte(words, p) != '=' && markupByte(words, p) != ' ') p++;
        uint key = nameHash(words, keyFrom, p - keyFrom);
        uint vf = p, vl = 0;
        if (p < close && markupByte(words, p) == '=') {
            vf = ++p;
            while (p < close && markupByte(words, p) != ' ') p++;
            vl = p - vf;
        }
        tag.pairKeys[tag.pairCount] = key;
        tag.pairFrom[tag.pairCount] = vf;
        tag.pairLen[tag.pairCount] = vl;
        tag.pairCount++;
        float v = markupNumber(words, vf, vl);
        if (key == TagWidth || key == TagSize) tag.width = v;
        else if (key == TagX) tag.at.x = v;
        else if (key == TagY) tag.at.y = v;
        else if (key == TagTo) tag.to = markupColour(words, vf, vl);
    }
    return true;
}

public struct SpanStyle {
    float4 colour, accent, back, glow, shadow;
    float4 gradientEnd;
    float2 shadowOffset;
    float size, outline, cps, indent, rise, weight;
    uint flags, link, align;
    uint code;
    uint gradientFrom;
    uint spanFrom;
    uint rotSpan;
    uint reveal;
    uint tagName;
    RichEffect effects[4];
    uint effectCount;
};

public bool tagChangesStyle(uint name)
{
    return name != TagWait && name != TagSpeed && name != TagBr && name != TagLb && name != TagRb
        && name != TagBullet && name != TagLeft && name != TagCenter && name != TagRight
        && name != TagJustify && name != TagIndent;
}

void writeEffectArg(uint* words, uint from, uint len, uint kind, inout uint args[6], uint slot)
{
    if (slot >= 6u) return;
    if (kind == 0u) args[slot] = asuint(markupNumber(words, from, len));
    else if (kind == 1u) args[slot] = uint(max(markupNumber(words, from, len), 0.0));
    else {
        float4 c = markupColour(words, from, len);
        if (c.a >= 0.0) args[slot] = packColour(c);
    }
}

public void applyTag(uint* words, inout SpanStyle st, MarkupTag tag, uint glyphs, uint spans)
{
    bool tinted = tag.tint.a >= 0;
    float4 tint = tag.tint;
    float2 offset = float2(tag.at.x < 1e8 ? tag.at.x : 3, tag.at.y < 1e8 ? tag.at.y : 4);
    switch (tag.name) {
        case TagB: st.flags |= RichBold; st.weight = max(st.weight, 700); return;
        case TagWeight: st.weight = clamp(tag.value, 1, 1000); return;
        case TagFont: st.code = tag.word == TagCode ? 1 : tag.word == TagSans ? 0 : st.code; return;
        case TagI: st.flags |= RichItalic; return;
        case TagU: st.flags |= RichUnder; return;
        case TagS: st.flags |= RichStrike; return;
        case TagColor:
        case TagColour: if (tinted) st.colour = tint; return;
        case TagSize: if (tag.valueLength > 0) st.size = tag.value; return;
        case TagOutline: st.accent = tinted ? tint : float4(0, 0, 0, 1); st.outline = tag.width > 0 ? tag.width : 0.1; return;
        case TagShadow: st.shadow = tinted ? tint : float4(0, 0, 0, 0.7); st.shadowOffset = offset; return;
        case TagGlow: st.glow = tinted ? tint : st.colour; return;
        case TagBg: st.back = tinted ? tint : float4(1, 1, 1, 0.15); return;
        case TagGradient:
            st.gradientEnd = tag.to.a >= 0 ? tag.to : float4(st.colour.rgb * 0.3, st.colour.a);
            if (tinted) st.colour = tint;
            st.gradientFrom = glyphs;
            return;
        case TagSpoiler: st.flags |= RichSpoiler; st.link = RichSpoilerLink + glyphs; st.spanFrom = glyphs; return;
        case TagCursor: st.flags |= RichCursor; return;
        case TagSup: st.rise -= st.size * 0.42; st.size *= 0.62; return;
        case TagSub: st.rise += st.size * 0.18; st.size *= 0.62; return;
        case TagLink: st.link = max(uint(tag.value), 1); st.colour = float4(0.45, 0.78, 1, 1); return;
        case TagLeft: st.align = 0; return;
        case TagCenter: st.align = 1; return;
        case TagRight: st.align = 2; return;
        case TagJustify: st.align = 3; return;
        case TagIndent: st.indent += tag.valueLength > 0 ? tag.value : st.size * 1.5; return;
        case TagSpeed: st.cps = tag.value; return;
        case TagReveal: st.reveal = tag.word; return;
        default: break;
    }

    if (_richIsEffect(tag.name)) {
        uint kinds = _richEffectKinds(tag.name);
        if ((kinds & 1u) != 0u) st.flags |= RichSpanHasLetter;
        if ((kinds & 2u) != 0u) st.flags |= RichSpanHasInk;
        if ((kinds & 4u) != 0u) st.flags |= RichSpanHasUnder;
        if (tag.name == 0xE38F1E5Du) st.flags |= RichAlwaysShown; // karaoke
        if (tag.name == 0xA5F4FD0Au) st.rotSpan = spans; // rotate
        // Span marker for [mark] rounded ends.
        st.spanFrom = glyphs;
        RichEffect fx = {};
        fx.id = tag.name;
        _richEffectDefaults(tag.name, fx.args);
        uint kind = 0u;
        if (tag.valueLength > 0u) {
            uint slot = _richEffectParam(tag.name, 0u, kind);
            writeEffectArg(words, tag.valueFrom, tag.valueLength, kind, fx.args, slot);
        }
        for (uint k = 0u; k < tag.pairCount; k++) {
            uint slot = _richEffectParam(tag.name, tag.pairKeys[k], kind);
            writeEffectArg(words, tag.pairFrom[k], tag.pairLen[k], kind, fx.args, slot);
        }
        if (st.effectCount < MaxSpanEffects) st.effects[st.effectCount++] = fx;
        else assert(false);
        return;
    }

    // Unknown tag names the span (Phase D letter reactions target spans by name).
    st.tagName = tag.name;
    st.spanFrom = glyphs;
}

public RichSpan packSpan(SpanStyle st, uint effectOffset)
{
    RichSpan sp = {};
    sp.size = st.size;
    sp.outline = st.outline;
    sp.lean = 0;
    sp.turn = 0;
    sp.middle = 0;
    sp.accent = packColour(st.accent);
    sp.back = packColour(st.back);
    sp.glow = packColour(st.glow);
    sp.shadow = packColour(st.shadow);
    sp.shadowOffset = packHalf2(st.shadowOffset);
    sp.link = st.link;
    sp.flags = st.flags;
    sp.effects = packSpanEffects(effectOffset, st.effectCount);
    sp.reveal = st.reveal;
    sp.tagName = st.tagName;
    return sp;
}
