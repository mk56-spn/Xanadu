module engine.rich.markup;
using engine.rich.glyphs;

// The markup, BBCode-like, read from a text's bytes (UTF-8, packed four to a word, low byte first). A tag is [name],
// [name=value] or [name=value key=value …] up to 64 bytes; [/name] closes back to the tag of that name, whatever is above
// it. A tag is known by a hash of its name in lower case.
//
//   [b] [i] [u] [s]                 bold, italic, underline, strike
//   [color=#f80] [color=gold]       #rgb, #rgba, #rrggbb, #rrggbbaa or a name;  [size=48]  [sup] [sub]  [weight=700]
//   [font=code]                     JetBrains Mono; [font=sans] back to Source Sans
//   [outline=#000 width=0.12]       [shadow=#000a x=3 y=4]  [glow=#4cf]  [neon=#f3c]  [bg=#2238]
//   [gradient=#f00 to=#00f]         over the span, start to end;  [rainbow]  [shimmer]  [glitch]
//   [wave amp=6 freq=4]  [shake amp=2]  [tornado amp=4]  [pulse]  [swing]  [bounce]  [spin]
//   [rotate=-12]                    the span turned as one piece about its middle (degrees; keep it to one line)
//   [skew=0.3]                      each glyph sheared (negative leans back)
//   [fire] [chrome] [chrome=gold] [emboss] [inner=#000b x=3 y=4] [hologram=#4cf] [mark=#ffe04a] [spoiler] [blink freq=3]
//   [link=3] … [/link]              hovered: lit and underlined; clicked: a LinkClicked event
//   [left] [center] [right] [justify]   a paragraph's alignment;  [indent=40]  [*] a bullet, hanging
//   [speed=40] [wait=0.6]           the typewriter's characters a second, and a pause
//   [reveal=pop|drop|fade|type|dissolve|burn|jelly]   how a typed glyph appears
//   [cursor]                        a caret after the last glyph typed: solid while typing, blinking after
//   [lb] [rb] [br]                  a literal [ or ], a line break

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
const uint TagNeon = 0x48DB3F45;  // neon
const uint TagBg = 0x3A2BA3A6;  // bg
const uint TagWave = 0xA9F017D4;  // wave
const uint TagShake = 0xBD8BB2F5;  // shake
const uint TagTornado = 0x741C818A;  // tornado
const uint TagPulse = 0x550BFE9E;  // pulse
const uint TagSwing = 0xB445ED49;  // swing
const uint TagBounce = 0x3363663D;  // bounce
const uint TagSpin = 0x0914D819;  // spin
const uint TagRainbow = 0x2B6CE2A9;  // rainbow
const uint TagGlitch = 0x05159AC8;  // glitch
const uint TagShimmer = 0x122417F4;  // shimmer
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
const uint TagFire = 0x8EAB16D9;  // fire
const uint TagChrome = 0x1018BE33;  // chrome
const uint TagEmboss = 0x185BB2AE;  // emboss
const uint TagInner = 0xD8DE6A27;  // inner
const uint TagHologram = 0x179D1742;  // hologram
const uint TagMark = 0xC77AE4A0;  // mark
const uint TagSpoiler = 0x91A4F059;  // spoiler
const uint TagBlink = 0x07617589;  // blink
const uint TagCursor = 0xE336320F;  // cursor
const uint TagRotate = 0xA5F4FD0A;  // rotate
const uint TagSkew = 0x4C880F27;  // skew
const uint TagAmp = 0x1D279A19;  // amp
const uint TagFreq = 0x8DB3DBF7;  // freq
const uint TagWidth = 0x95876E1F;  // width
const uint TagX = 0xFD0C5087;  // x
const uint TagY = 0xFC0C4EF4;  // y
const uint TagTo = 0x42454824;  // to
const uint TagPop = 0x51335FD0;  // pop
const uint TagDrop = 0xA9A58D8C;  // drop
const uint TagFade = 0xF16D8413;  // fade
const uint TagType = 0x5127F14D;  // type
const uint TagDissolve = 0xD1A3606A;  // dissolve
const uint TagBurn = 0x51F91098;  // burn
const uint TagJelly = 0x76FC123B;  // jelly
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

public const uint MarkupDepth = 16;        // tags open at once

/// Byte `i` of the markup.
public uint markupByte(uint* words, uint i) { return (words[i >> 2] >> ((i & 3) * 8)) & 0xFF; }

/// The hash a tag, an attribute or a named value is known by: FNV-1a of its bytes in lower case.
uint nameHash(uint* words, uint from, uint count)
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

/// A number as written: a sign, digits, a point.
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

/// A colour by name; alpha below 0 when it is no colour.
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

/// A colour as written: #rgb, #rgba, #rrggbb, #rrggbbaa or a name; alpha below 0 when it is none of them.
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

/// One tag as written.
public struct MarkupTag {
    uint name;
    bool closing;
    uint word;              // the hash of its value, for [font=code] and [reveal=drop]
    uint valueLength;
    float value;            // its value as a number
    float4 tint;            // its value as a colour (alpha below 0: none)
    float amp, freq, width; // below 0: not given
    float2 at;              // x and y, 1e9: not given
    float4 to;              // alpha below 0: not given
    uint end;               // the byte after its ']'
};

/// Reads the tag whose '[' is byte `open`; false when there is no ']' within 64 bytes (the '[' is then text).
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
    tag.word = nameHash(words, valueFrom, tag.valueLength);
    tag.value = markupNumber(words, valueFrom, tag.valueLength);
    tag.tint = markupColour(words, valueFrom, tag.valueLength);
    tag.amp = -1;
    tag.freq = -1;
    tag.width = -1;
    tag.at = float2(1e9, 1e9);
    tag.to = float4(0, 0, 0, -1);
    for (uint pair = 0; pair < 4 && p < close; pair++) {
        while (p < close && markupByte(words, p) == ' ') p++;
        uint keyFrom = p;
        while (p < close && markupByte(words, p) != '=' && markupByte(words, p) != ' ') p++;
        uint key = nameHash(words, keyFrom, p - keyFrom);
        uint vf = p, vl = 0;
        if (p < close && markupByte(words, p) == '=') {
            vf = ++p;
            while (p < close && markupByte(words, p) != ' ') p++;
            vl = p - vf;
        }
        float v = markupNumber(words, vf, vl);
        if (key == TagAmp) tag.amp = v;
        else if (key == TagFreq) tag.freq = v;
        else if (key == TagWidth || key == TagSize) tag.width = v;
        else if (key == TagX) tag.at.x = v;
        else if (key == TagY) tag.at.y = v;
        else if (key == TagTo) tag.to = markupColour(words, vf, vl);
    }
    return true;
}

/// The style a span of text has: what a tag changes, kept on a stack to put back on its close.
public struct SpanStyle {
    float4 colour, accent, back, glow, shadow, inner;
    float4 gradientEnd;     // alpha below 0: none
    float2 motion;          // amplitude (pixels), frequency
    float2 shadowOffset;
    float2 turn;            // a [rotate] span's radians, the glyphs' skew
    float size, outline, cps, indent, rise, weight;
    uint flags, link, align;
    uint code;              // 1: the code font
    uint gradientFrom;      // the glyph a gradient started at
    uint spanFrom;          // the glyph a [mark], [spoiler] or [rotate] started at
};

/// Applies an opening tag, `glyphs` of them laid before it. Unknown names change nothing.
public void applyTag(inout SpanStyle st, MarkupTag tag, uint glyphs)
{
    bool tinted = tag.tint.a >= 0;
    float4 tint = tag.tint;
    float2 offset = float2(tag.at.x < 1e8 ? tag.at.x : 3, tag.at.y < 1e8 ? tag.at.y : 4);
    switch (tag.name) {
        case TagB: st.flags |= RichBold; st.weight = max(st.weight, 700); break;
        case TagWeight: st.weight = clamp(tag.value, 1, 1000); break;
        case TagFont: st.code = tag.word == TagCode ? 1 : tag.word == TagSans ? 0 : st.code; break;
        case TagI: st.flags |= RichItalic; break;
        case TagU: st.flags |= RichUnder; break;
        case TagS: st.flags |= RichStrike; break;
        case TagColor:
        case TagColour: if (tinted) st.colour = tint; break;
        case TagSize: if (tag.valueLength > 0) st.size = tag.value; break;
        case TagOutline: st.accent = tinted ? tint : float4(0, 0, 0, 1); st.outline = tag.width > 0 ? tag.width : 0.1; break;
        case TagShadow: st.shadow = tinted ? tint : float4(0, 0, 0, 0.7); st.shadowOffset = offset; break;
        case TagGlow: st.glow = tinted ? tint : st.colour; break;
        case TagNeon: st.glow = tinted ? tint : st.colour; st.flags |= RichNeon; break;
        case TagBg: st.back = tinted ? tint : float4(1, 1, 1, 0.15); break;
        case TagGradient:
            st.gradientEnd = tag.to.a >= 0 ? tag.to : float4(st.colour.rgb * 0.3, st.colour.a);
            if (tinted) st.colour = tint;
            st.gradientFrom = glyphs;
            break;
        case TagRainbow: st.flags |= RichRainbow; break;
        case TagShimmer: st.flags |= RichShimmer; break;
        case TagGlitch: st.flags |= RichGlitch; break;
        case TagWave: st.flags |= RichWave; break;
        case TagShake: st.flags |= RichShake; break;
        case TagTornado: st.flags |= RichTornado; break;
        case TagPulse: st.flags |= RichPulse; break;
        case TagSwing: st.flags |= RichSwing; break;
        case TagBounce: st.flags |= RichBounce; break;
        case TagSpin: st.flags |= RichSpin; break;
        case TagFire: st.flags |= RichFire; break;
        case TagChrome: st.flags |= RichChrome; if (tinted) st.colour = tint; break;
        case TagEmboss: st.flags |= RichEmboss; if (tinted) st.colour = tint; break;
        case TagInner: st.flags |= RichInner; st.inner = tinted ? tint : float4(0, 0, 0, 0.75); st.shadowOffset = offset; break;
        case TagHologram:
            st.flags |= RichHologram;
            st.glow = tinted ? float4(tint.rgb, tint.a * 0.45) : float4(0.3, 0.85, 1, 0.45);
            break;
        case TagMark: st.flags |= RichMark; st.back = tinted ? tint : float4(1, 0.86, 0.1, 0.55); st.spanFrom = glyphs; break;
        case TagSpoiler: st.flags |= RichSpoiler; st.link = RichSpoilerLink + glyphs; st.spanFrom = glyphs; break;
        case TagBlink: st.flags |= RichBlink; break;
        case TagCursor: st.flags |= RichCursor; break;
        case TagRotate: st.turn.x = tag.value * 0.0174533; st.spanFrom = glyphs; break;
        case TagSkew: st.turn.y = tag.valueLength > 0 ? tag.value : 0.25; break;
        case TagSup: st.rise -= st.size * 0.42; st.size *= 0.62; break;
        case TagSub: st.rise += st.size * 0.18; st.size *= 0.62; break;
        case TagLink: st.link = max(uint(tag.value), 1); st.colour = float4(0.45, 0.78, 1, 1); break;
        case TagLeft: st.align = 0; break;
        case TagCenter: st.align = 1; break;
        case TagRight: st.align = 2; break;
        case TagJustify: st.align = 3; break;
        case TagIndent: st.indent += tag.valueLength > 0 ? tag.value : st.size * 1.5; break;
        case TagSpeed: st.cps = tag.value; break;
        case TagReveal: {
            uint mode = tag.word == TagDrop ? RevealDrop : tag.word == TagFade ? RevealFade : tag.word == TagType ? RevealType
                : tag.word == TagDissolve ? RevealDissolve : tag.word == TagBurn ? RevealBurn : tag.word == TagJelly ? RevealJelly : RevealPop;
            st.flags = (st.flags & ~(RichRevealMask << RichRevealShift)) | (mode << RichRevealShift);
            break;
        }
        default: break;
    }
    if (tag.amp >= 0) st.motion.x = tag.amp;
    if (tag.freq >= 0) st.motion.y = tag.freq;
}
