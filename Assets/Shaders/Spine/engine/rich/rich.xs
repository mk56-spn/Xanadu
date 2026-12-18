module engine.rich.rich;
use engine.text;

// Rich text on the Spine: markup in, laid and animated glyphs out, all of it on the GPU.
//
// An entity wears `RichText` (which bytes of `richBytes` hold its markup, how big, how fast it types) and a
// `DrawRect` (the box it wraps in). `rich_layout` (layout.xs) reads the markup each frame on one thread an entity:
// tags open and close styles on a stack, words wrap at the box, lines take the tallest size on them and align, and
// every glyph goes out three times into the entity's `DynamicMesh` (its background, its shadow and glow, its ink).
// `rich_corners` moves each glyph (wave, shake, tornado, swing, the typewriter's pop) and `rich_look` shades it from
// the font strip's distance field: bold, outline, glow, shadow, gradients, rainbow, glitch, shimmer (draw.xs).
//
// The markup, BBCode-like (any tag closes with [/name]; a close pops back to its own open, whatever is above it):
//   [b] [i] [u] [s]                 bold, italic (a shear), underline, strike
//   [color=#f80] [color=gold]       #rgb, #rgba, #rrggbb, #rrggbbaa or a name;  [size=48]  [sup] [sub]
//   [outline=#000 width=0.12]       [shadow=#000a x=3 y=4]  [glow=#4cf]  [neon=#f3c]  [bg=#2238]
//   [gradient=#f00 to=#00f]         over the span, start to end;  [rainbow]  [shimmer]  [glitch]
//   [wave amp=6 freq=4]  [shake amp=2]  [tornado amp=4]  [pulse]  [swing]  [bounce]  [spin]
//   [link=3] … [/link]              hovered: lit and underlined; clicked: `RichState.clicked` is 3
//   [left] [center] [right] [justify]   a paragraph's alignment;  [indent=40]  [*] a bullet, hanging
//   [icon=star]                     dot star heart note diamond arrow check cross, inline at the text's size
//   [speed=40] [wait=0.6]           the typewriter's characters a second, and a pause;
//   [reveal=pop|drop|fade|type|dissolve|burn|jelly]   how a typed glyph appears: dissolve eats it in through noise,
//                                   burn does it behind a glowing ember edge, jelly lands it squashed and wobbling
//   [cursor]                        a caret after the last glyph typed: solid while typing, blinking after
//   [fire]                          flames licking up off the letters, the ink white-hot at its root
//   [chrome] [chrome=gold]          bevelled mirror metal (sky above the horizon, ground below), tinted by a colour
//   [emboss]                        the same bevel lit in the text's own colour
//   [inner=#000b x=3 y=4]           an inner shadow: the light that casts [shadow] (the same x and y) cut into the ink
//   [hologram=#4cf]                 a projected look: scanlines, a rolling band, colour fringes, a flicker
//   [mark=#ffe04a]                  a highlighter pen stroke behind the text, ragged and rounded at its ends
//   [spoiler]                       hidden under drifting dust until hovered; a click keeps it shown
//   [blink freq=3]                  on and off
//   [rotate=-12]                    the span turned as one piece about its middle (degrees; keep it to one line)
//   [skew=0.3]                      each glyph sheared (negative leans back)
//   [font=sans] [font=mono]     the face: Source Sans (outlines, kerned, ligatures, marks) or the mono strip
//   [font=code]                 JetBrains Mono's outlines, a code point a glyph. In every face a character the face
//                               lacks comes from the next engine font that has it (Symbols 2, Emoji, Mono), so
//                               arrows, chess pieces and emoji work in any text
//   [weight=700]                a variable face's weight (200..900); [b] is 700 in it
//   [lb] [rb] [br]                  a literal [ or ], a line break
// A click while it types shows the rest at once. An entity that also wears `TextEdit` is an editable field (edit.xs).

/// A text whose mesh is its own each frame: laid fresh into the frame arena (never kept, kept.xs), with one spare row
/// after its three layers for a system to add a quad to (edit.xs's caret). Every editable field wears it.
public tag RichOwnMesh;

public const uint RichMostBytes = 65536u;      // markup bytes richBytes holds, every entity's together
public const uint RichDepth = 16u;             // tags open at once
public const uint RichIconBase = 0x200000u;    // a glyph's code from this is an icon (past every code point)
public const uint RichOutline = 0x80000000u;   // a glyph drawn from a font's outline: this bit and its cache slot

public pool Buffer richBytes[1] { type: uint, rows: 16384 };   // RichMostBytes / 4, low byte first

/// Glyph flags.
public const uint RichBold = 1u << 0u;
public const uint RichItalic = 1u << 1u;
public const uint RichUnder = 1u << 2u;
public const uint RichStrike = 1u << 3u;
public const uint RichWave = 1u << 4u;
public const uint RichShake = 1u << 5u;
public const uint RichTornado = 1u << 6u;
public const uint RichPulse = 1u << 7u;
public const uint RichRainbow = 1u << 8u;
public const uint RichGlitch = 1u << 9u;
public const uint RichSwing = 1u << 10u;
public const uint RichBounce = 1u << 11u;
public const uint RichShimmer = 1u << 12u;
public const uint RichSpin = 1u << 13u;
public const uint RichNeon = 1u << 14u;
public const uint RichSpace = 1u << 15u;       // a space: wraps, stretches when justified, draws only its decorations
public const uint RichRevealShift = 24u;       // three bits: 0 pop, 1 drop, 2 fade, 3 type, 4 dissolve, 5 burn, 6 jelly
public const uint RichRevealMask = 7u;
public const uint RichLayerShift = 28u;        // two bits: 0 background, 1 shadow and glow, 2 ink

/// Effect flags (RichGlyph.fx), the looks past the first sixteen.
public const uint RichFxFire = 1u << 0u;
public const uint RichFxChrome = 1u << 1u;
public const uint RichFxEmboss = 1u << 2u;
public const uint RichFxInner = 1u << 3u;
public const uint RichFxHolo = 1u << 4u;
public const uint RichFxMark = 1u << 5u;
public const uint RichFxSpoiler = 1u << 6u;
public const uint RichFxBlink = 1u << 7u;
public const uint RichFxCursor = 1u << 8u;
public const uint RichFxStart = 1u << 9u;      // the first glyph of a [mark] or [spoiler]: its rounded end
public const uint RichFxEnd = 1u << 10u;       // the last

/// A spoiler hovers as a link does, under its own id: this plus its first glyph's ordinal.
public const uint RichSpoilerBase = 0x40000000u;

/// What an entity's text is and how it shows: `count` bytes of `richBytes` from byte `first` (a multiple of 4), the em
/// in pixels, the colour outside any [color], line spacing, the typewriter's characters a second (0: all at once), the
/// alignment outside any [center] / [right] / [justify] (0..3) and the sound a typed character ticks (a Sound… + 1; 0
/// silent).
public component RichText {
    uint first;
    uint count;
    float size = 32.0;
    float spacing = 1.0;
    float4 colour = float4(1.0, 1.0, 1.0, 1.0);
    float cps = 0.0;
    uint align = 0u;
    uint voice = 0u;
    uint face = 0u;     // 0 the mono strip, 1 Source Sans (outlines, shaped), 2 JetBrains Mono (outlines)
}

/// What the text is doing, kept by rich_layout: seconds since it started typing, the link under the pointer and the
/// one last clicked (0: none), when that was, the laid text's height in pixels, glyphs in all and shown so far.
/// The rest is the layout cache's (kept.xs): the hash of what was laid (0: nothing kept), the ring row its glyphs
/// start at, whether any is in a link, and on the clock when the typewriter is done and the last glyph shows.
public component RichState {
    float clock;
    uint hover;
    uint clicked;
    float clickedAt;
    float height;
    uint glyphs;
    uint shown;
    uint typing;
    uint2 laid;
    uint kept;
    uint links;
    float typed;
    float revealed;
}

/// One glyph laid: its pen at the baseline (target pixels), em, code (an icon past RichIconBase), the line round it
/// (top and height, pixels), its advance, its ordinal, flags and link, when it shows on the text's clock
/// (`RichState.clock`; the typewriter's reveal is the clock less it, so a kept glyph types without being laid again),
/// its look's colours and numbers, and the markup byte (from RichText.first) its character or cluster starts at.
public struct RichGlyph {
    float2 at;
    float size;
    uint code;
    float lineTop;
    float lineHeight;
    float advance;
    uint index;
    uint flags;
    uint link;
    float revealAt;
    float outline;      // outline width, em
    float4 colour;
    float4 accent;      // outline colour
    float4 back;        // background colour
    float4 glow;        // glow (or neon) colour
    float4 shadow;      // shadow colour, offset in .. motion
    float4 motion;      // amplitude (pixels), frequency, shadow x, shadow y
    uint fx;            // RichFx… flags
    float4 shape;       // a [rotate] span's turn (radians), skew, the glyph's pen from the span's middle (pixels), 0
    float4 inner;       // inner shadow colour, cast by the shadow's offset (motion.zw)
    uint source;        // where in the markup it came from: what a caret or a click maps to (engine/rich/edit.xs)
};

/// The style a span has: what a tag changes, kept on the stack to put back on its close.
public struct RichStyle {
    float4 colour;
    float4 accent;
    float4 back;
    float4 glow;
    float4 shadow;
    float4 motion;
    float4 gradTo;      // a gradient's end colour (a < 0: none)
    float size;
    float outline;
    float cps;
    float indent;
    float rise;         // baseline shift, pixels (up is negative)
    uint flags;
    uint link;
    uint align;
    uint gradFrom;      // the glyph a gradient started at
    uint face;
    float weight;       // design weight for a variable face
    uint fx;
    float4 shape;
    float4 inner;
    uint spanFrom;      // the glyph a [mark], [spoiler] or [rotate] started at
};

static const uint2 RichNFont = uint2(0x746E6F66u, 0x00000000u);
static const uint2 RichNWeight = uint2(0x67696577u, 0x00007468u);
static const uint2 RichNSans = uint2(0x736E6173u, 0x00000000u);
static const uint2 RichNMono = uint2(0x6F6E6F6Du, 0x00000000u);
static const uint2 RichNCode = uint2(0x65646F63u, 0x00000000u);
static const uint2 RichNB = uint2(0x00000062u, 0x00000000u);
static const uint2 RichNI = uint2(0x00000069u, 0x00000000u);
static const uint2 RichNU = uint2(0x00000075u, 0x00000000u);
static const uint2 RichNS = uint2(0x00000073u, 0x00000000u);
static const uint2 RichNColor = uint2(0x6F6C6F63u, 0x00000072u);
static const uint2 RichNColour = uint2(0x6F6C6F63u, 0x00007275u);
static const uint2 RichNSize = uint2(0x657A6973u, 0x00000000u);
static const uint2 RichNOutline = uint2(0x6C74756Fu, 0x00656E69u);
static const uint2 RichNShadow = uint2(0x64616873u, 0x0000776Fu);
static const uint2 RichNGlow = uint2(0x776F6C67u, 0x00000000u);
static const uint2 RichNNeon = uint2(0x6E6F656Eu, 0x00000000u);
static const uint2 RichNBg = uint2(0x00006762u, 0x00000000u);
static const uint2 RichNWave = uint2(0x65766177u, 0x00000000u);
static const uint2 RichNShake = uint2(0x6B616873u, 0x00000065u);
static const uint2 RichNTornado = uint2(0x6E726F74u, 0x006F6461u);
static const uint2 RichNPulse = uint2(0x736C7570u, 0x00000065u);
static const uint2 RichNSwing = uint2(0x6E697773u, 0x00000067u);
static const uint2 RichNBounce = uint2(0x6E756F62u, 0x00006563u);
static const uint2 RichNRainbow = uint2(0x6E696172u, 0x00776F62u);
static const uint2 RichNGlitch = uint2(0x74696C67u, 0x00006863u);
static const uint2 RichNShimmer = uint2(0x6D696873u, 0x0072656Du);
static const uint2 RichNSpin = uint2(0x6E697073u, 0x00000000u);
static const uint2 RichNSup = uint2(0x00707573u, 0x00000000u);
static const uint2 RichNSub = uint2(0x00627573u, 0x00000000u);
static const uint2 RichNUrl = uint2(0x006C7275u, 0x00000000u);
static const uint2 RichNLink = uint2(0x6B6E696Cu, 0x00000000u);
static const uint2 RichNIcon = uint2(0x6E6F6369u, 0x00000000u);
static const uint2 RichNCenter = uint2(0x746E6563u, 0x00007265u);
static const uint2 RichNRight = uint2(0x68676972u, 0x00000074u);
static const uint2 RichNLeft = uint2(0x7466656Cu, 0x00000000u);
static const uint2 RichNJustify = uint2(0x7473756Au, 0x00796669u);
static const uint2 RichNIndent = uint2(0x65646E69u, 0x0000746Eu);
static const uint2 RichNUl = uint2(0x00006C75u, 0x00000000u);
static const uint2 RichNSpeed = uint2(0x65657073u, 0x00000064u);
static const uint2 RichNWait = uint2(0x74696177u, 0x00000000u);
static const uint2 RichNReveal = uint2(0x65766572u, 0x00006C61u);
static const uint2 RichNGradient = uint2(0x64617267u, 0x746E6569u);
static const uint2 RichNLb = uint2(0x0000626Cu, 0x00000000u);
static const uint2 RichNRb = uint2(0x00006272u, 0x00000000u);
static const uint2 RichNBr = uint2(0x00007262u, 0x00000000u);
static const uint2 RichNBullet = uint2(0x0000002Au, 0x00000000u);
static const uint2 RichNAmp = uint2(0x00706D61u, 0x00000000u);
static const uint2 RichNFreq = uint2(0x71657266u, 0x00000000u);
static const uint2 RichNTo = uint2(0x00006F74u, 0x00000000u);
static const uint2 RichNWidth = uint2(0x74646977u, 0x00000068u);
static const uint2 RichNRed = uint2(0x00646572u, 0x00000000u);
static const uint2 RichNGreen = uint2(0x65657267u, 0x0000006Eu);
static const uint2 RichNBlue = uint2(0x65756C62u, 0x00000000u);
static const uint2 RichNYellow = uint2(0x6C6C6579u, 0x0000776Fu);
static const uint2 RichNCyan = uint2(0x6E617963u, 0x00000000u);
static const uint2 RichNMagenta = uint2(0x6567616Du, 0x0061746Eu);
static const uint2 RichNWhite = uint2(0x74696877u, 0x00000065u);
static const uint2 RichNBlack = uint2(0x63616C62u, 0x0000006Bu);
static const uint2 RichNOrange = uint2(0x6E61726Fu, 0x00006567u);
static const uint2 RichNPink = uint2(0x6B6E6970u, 0x00000000u);
static const uint2 RichNPurple = uint2(0x70727570u, 0x0000656Cu);
static const uint2 RichNGold = uint2(0x646C6F67u, 0x00000000u);
static const uint2 RichNGray = uint2(0x79617267u, 0x00000000u);
static const uint2 RichNGrey = uint2(0x79657267u, 0x00000000u);
static const uint2 RichNLime = uint2(0x656D696Cu, 0x00000000u);
static const uint2 RichNSky = uint2(0x00796B73u, 0x00000000u);
static const uint2 RichNMint = uint2(0x746E696Du, 0x00000000u);
static const uint2 RichNCoral = uint2(0x61726F63u, 0x0000006Cu);
static const uint2 RichNDot = uint2(0x00746F64u, 0x00000000u);
static const uint2 RichNStar = uint2(0x72617473u, 0x00000000u);
static const uint2 RichNHeart = uint2(0x72616568u, 0x00000074u);
static const uint2 RichNNote = uint2(0x65746F6Eu, 0x00000000u);
static const uint2 RichNDiamond = uint2(0x6D616964u, 0x00646E6Fu);
static const uint2 RichNArrow = uint2(0x6F727261u, 0x00000077u);
static const uint2 RichNCheck = uint2(0x63656863u, 0x0000006Bu);
static const uint2 RichNCross = uint2(0x736F7263u, 0x00000073u);
static const uint2 RichNPop = uint2(0x00706F70u, 0x00000000u);
static const uint2 RichNDrop = uint2(0x706F7264u, 0x00000000u);
static const uint2 RichNFade = uint2(0x65646166u, 0x00000000u);
static const uint2 RichNType = uint2(0x65707974u, 0x00000000u);
static const uint2 RichNFire = uint2(0x65726966u, 0x00000000u);
static const uint2 RichNChrome = uint2(0x6F726863u, 0x0000656Du);
static const uint2 RichNMetal = uint2(0x6174656Du, 0x0000006Cu);
static const uint2 RichNEmboss = uint2(0x6F626D65u, 0x00007373u);
static const uint2 RichNInner = uint2(0x656E6E69u, 0x00000072u);
static const uint2 RichNHologram = uint2(0x6F6C6F68u, 0x6D617267u);
static const uint2 RichNHolo = uint2(0x6F6C6F68u, 0x00000000u);
static const uint2 RichNMark = uint2(0x6B72616Du, 0x00000000u);
static const uint2 RichNSpoiler = uint2(0x696F7073u, 0x0072656Cu);
static const uint2 RichNBlink = uint2(0x6E696C62u, 0x0000006Bu);
static const uint2 RichNCursor = uint2(0x73727563u, 0x0000726Fu);
static const uint2 RichNRotate = uint2(0x61746F72u, 0x00006574u);
static const uint2 RichNSkew = uint2(0x77656B73u, 0x00000000u);
static const uint2 RichNDissolve = uint2(0x73736964u, 0x65766C6Fu);
static const uint2 RichNBurn = uint2(0x6E727562u, 0x00000000u);
static const uint2 RichNJelly = uint2(0x6C6C656Au, 0x00000079u);

/// Byte `i` of the markup.
public uint richByte(uint* bytes, uint i) { return (bytes[i >> 2u] >> ((i & 3u) * 8u)) & 0xFFu; }

/// Up to eight bytes from `from`, lower case, packed as the RichN… names are.
uint2 richName(uint* bytes, uint from, uint len)
{
    uint2 n = uint2(0u, 0u);
    for (uint k = 0u; k < min(len, 8u); k++) {
        uint c = richByte(bytes, from + k);
        if (c >= 65u && c <= 90u) c += 32u;
        if (k < 4u) n.x |= c << (k * 8u);
        else n.y |= c << ((k - 4u) * 8u);
    }
    return len > 8u ? uint2(0u, 0u) : n;
}

/// Writes byte `i` of the markup (one thread at a time over a word).
public void richPut(uint* bytes, uint i, uint c)
{
    uint shift = (i & 3u) * 8u;
    bytes[i >> 2u] = (bytes[i >> 2u] & ~(0xFFu << shift)) | ((c & 0xFFu) << shift);
}

/// Byte `i` of a `string` declaration, given the word it sits in.
public uint richPacked(uint word, uint i) { return (word >> ((i & 3u) * 8u)) & 0xFFu; }

bool richIs(uint2 a, uint2 b) { return all(a == b); }

uint richHexDigit(uint c)
{
    if (c >= 48u && c <= 57u) return c - 48u;
    if (c >= 97u && c <= 102u) return c - 87u;
    if (c >= 65u && c <= 70u) return c - 55u;
    return 0u;
}

/// A number as written: digits, a point, a sign.
float richNumber(uint* bytes, uint from, uint len)
{
    float v = 0.0, scale = 1.0, sign = 1.0;
    bool point = false;
    for (uint k = 0u; k < len; k++) {
        uint c = richByte(bytes, from + k);
        if (c == 45u) sign = -1.0;
        else if (c == 46u) point = true;
        else if (c >= 48u && c <= 57u) {
            if (point) { scale *= 0.1; v += float(c - 48u) * scale; }
            else v = v * 10.0 + float(c - 48u);
        }
    }
    return v * sign;
}

/// A colour by name.
float4 richNamed(uint2 n, float4 otherwise)
{
    if (richIs(n, RichNRed)) return float4(1.0, 0.27, 0.27, 1.0);
    if (richIs(n, RichNGreen)) return float4(0.3, 0.9, 0.4, 1.0);
    if (richIs(n, RichNBlue)) return float4(0.3, 0.5, 1.0, 1.0);
    if (richIs(n, RichNYellow)) return float4(1.0, 0.92, 0.3, 1.0);
    if (richIs(n, RichNCyan)) return float4(0.3, 0.95, 1.0, 1.0);
    if (richIs(n, RichNMagenta)) return float4(1.0, 0.3, 0.9, 1.0);
    if (richIs(n, RichNWhite)) return float4(1.0, 1.0, 1.0, 1.0);
    if (richIs(n, RichNBlack)) return float4(0.0, 0.0, 0.0, 1.0);
    if (richIs(n, RichNOrange)) return float4(1.0, 0.6, 0.2, 1.0);
    if (richIs(n, RichNPink)) return float4(1.0, 0.55, 0.75, 1.0);
    if (richIs(n, RichNPurple)) return float4(0.65, 0.4, 1.0, 1.0);
    if (richIs(n, RichNGold)) return float4(1.0, 0.8, 0.25, 1.0);
    if (richIs(n, RichNGray) || richIs(n, RichNGrey)) return float4(0.6, 0.62, 0.66, 1.0);
    if (richIs(n, RichNLime)) return float4(0.7, 1.0, 0.3, 1.0);
    if (richIs(n, RichNSky)) return float4(0.45, 0.78, 1.0, 1.0);
    if (richIs(n, RichNMint)) return float4(0.5, 1.0, 0.8, 1.0);
    if (richIs(n, RichNCoral)) return float4(1.0, 0.5, 0.42, 1.0);
    return otherwise;
}

/// A colour as written: #rgb, #rgba, #rrggbb, #rrggbbaa or a name; `otherwise` when it is none of them.
float4 richColour(uint* bytes, uint from, uint len, float4 otherwise)
{
    if (len == 0u) return otherwise;
    if (richByte(bytes, from) != 35u) return richNamed(richName(bytes, from, len), otherwise);
    uint d = len - 1u;
    float4 c = float4(0.0, 0.0, 0.0, 1.0);
    if (d == 3u || d == 4u) {
        for (uint k = 0u; k < d; k++) c[k] = float(richHexDigit(richByte(bytes, from + 1u + k))) / 15.0;
        return c;
    }
    if (d == 6u || d == 8u) {
        for (uint k = 0u; k < d / 2u; k++)
            c[k] = float(richHexDigit(richByte(bytes, from + 1u + 2u * k)) * 16u + richHexDigit(richByte(bytes, from + 2u + 2u * k))) / 255.0;
        return c;
    }
    return otherwise;
}

/// An icon's number by name (RichIconBase + k), 0 for none.
uint richIcon(uint2 n)
{
    if (richIs(n, RichNDot)) return RichIconBase;
    if (richIs(n, RichNStar)) return RichIconBase + 1u;
    if (richIs(n, RichNHeart)) return RichIconBase + 2u;
    if (richIs(n, RichNNote)) return RichIconBase + 3u;
    if (richIs(n, RichNDiamond)) return RichIconBase + 4u;
    if (richIs(n, RichNArrow)) return RichIconBase + 5u;
    if (richIs(n, RichNCheck)) return RichIconBase + 6u;
    if (richIs(n, RichNCross)) return RichIconBase + 7u;
    return 0u;
}

/// The line metrics of an em: above the baseline, below it, a character's advance.
float richAscent(float size) { return TextBaseline * size / TextEm; }
float richDescent(float size) { return (TextLineHeight - TextBaseline) * size / TextEm; }
float richAdvance(float size, uint code) { return code >= RichIconBase ? size * 0.9 : TextAdvance * size / TextEm; }
bool richIsOutline(uint code) { return (code & RichOutline) != 0u; }
bool richIsIcon(uint code) { return !richIsOutline(code) && code >= RichIconBase; }

float3 richHue(float h)
{
    float3 p = abs(frac(float3(h, h + 2.0 / 3.0, h + 1.0 / 3.0)) * 6.0 - 3.0);
    return saturate(p - 1.0);
}

float richHash(uint a, uint b)
{
    uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u;
    h ^= h >> 15u; h *= 0x2C1B3C6Du; h ^= h >> 12u;
    return float(h & 0xFFFFu) / 65535.0;
}
