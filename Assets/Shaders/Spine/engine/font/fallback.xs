module engine.font.fallback;
use engine.font.sfnt;
use engine.font.fonts;

// Font fallback: a code point is drawn by the first engine font whose cmap has it, in the order Sans, Symbols2, Emoji,
// Mono (the font numbers' order, fonts.xs). Presentation follows the code point after it:
//   - U+FE0F (emoji presentation) puts Emoji first, so U+2764 U+FE0F is the emoji heart;
//   - U+FE0E (text presentation) puts Emoji last, so a text font draws it when any has it;
//   - otherwise the default order, which gives text-default characters (U+2764, U+263A) to Symbols2 and
//     emoji-default ones (U+1F600) to Emoji, as no text font has those.
// Zero-width format characters (variation selectors, joiners, the BOM) are no glyph at all: FontNone, skip them and
// advance by nothing. Emoji sequences (ZWJ families, skin tones, flags, keycaps) are not joined: that is GSUB's job
// (shape.xs), and each part falls back on its own.

public const uint FontNone = 0xFFFFFFFFu;

/// Code points that are drawn as nothing and take no room: variation selectors (FE00..FE0F, E0100..E01EF), ZWSP, ZWNJ,
/// ZWJ, word joiner, BOM, and the tag characters of flag sequences (E0020..E007F).
bool fontIgnorable(uint cp)
{
    return (cp >= 0xFE00u && cp <= 0xFE0Fu) || (cp >= 0x200Bu && cp <= 0x200Du) || cp == 0x2060u || cp == 0xFEFFu
        || (cp >= 0xE0100u && cp <= 0xE01EFu) || (cp >= 0xE0020u && cp <= 0xE007Fu);
}

/// The order fonts are tried in for a code point followed by `next`, one font number a nibble, first lowest.
uint fontFallbackOrder(uint next)
{
    if (next == 0xFE0Fu) return 0x3102u;     // Emoji, Sans, Symbols2, Mono
    if (next == 0xFE0Eu) return 0x2310u;     // Sans, Symbols2, Mono, Emoji
    return 0x3210u;                          // Sans, Symbols2, Emoji, Mono
}

/// The font and glyph that draw code point `cp` (followed by `next`, 0 at the end): uint2(font, gid). A zero-width
/// code point gives uint2(FontNone, 0); one no font has gives Sans's .notdef, uint2(FontSans, 0).
public uint2 fontFallback(FontSet fonts, FontFaces faces, uint cp, uint next)
{
    if (fontIgnorable(cp)) return uint2(FontNone, 0u);
    uint order = fontFallbackOrder(next);
    for (uint k = 0u; k < FontCount; k++) {
        uint font = (order >> (4u * k)) & 15u;
        uint gid = fontGlyph(fontOf(fonts, font), fontFaceOf(faces, font), cp);
        if (gid != 0u) return uint2(font, gid);
    }
    return uint2(FontSans, 0u);
}
