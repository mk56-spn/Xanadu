module engine.font.files;
using engine.font.sfnt;

// The engine's fonts, each a file's bytes on the GPU, and which of them draws a character. A font has a number (6 bits of a
// glyph's key), and the numbers are also the order a character is looked for: the first font that has it draws it.

public const uint FontSans = 0;
public const uint FontSymbols2 = 1;
public const uint FontEmoji = 2;
public const uint FontMono = 3;
public const uint FontCount = 4;
/// A character that draws nothing and takes no room.
public const uint FontNone = 0xFFFFFFFF;

/// Source Sans 3, variable (weight 200 to 900): Latin, Greek, Cyrillic, Vietnamese, with kerning, ligatures and marks.
public pool Buffer fontSans { type: uint, rows: 163840, bytes: "Fonts/SourceSans3-Variable.ttf" };
/// Noto Sans Symbols 2: arrows, chess, cards, dominoes, braille, shapes, technical signs.
public pool Buffer fontSymbols2 { type: uint, rows: 172032, bytes: "Fonts/NotoSansSymbols2-Regular.ttf" };
/// Noto Emoji, monochrome outlines: glyphs of up to 2479 points.
public pool Buffer fontEmoji { type: uint, rows: 229376, bytes: "Fonts/NotoEmoji-Regular.ttf" };
/// JetBrains Mono, for code.
public pool Buffer fontMono { type: uint, rows: 73728, bytes: "Fonts/JetBrainsMono-Regular.ttf" };

/// Every font's bytes, by number.
public struct FontSet {
    uint* sans;
    uint* symbols2;
    uint* emoji;
    uint* mono;
};

/// Every font's table directory, by number.
public struct FontFaces {
    FontFace sans;
    FontFace symbols2;
    FontFace emoji;
    FontFace mono;
};

public FontSet fontSet()
{
    FontSet s;
    s.sans = fontSans.slot(0);
    s.symbols2 = fontSymbols2.slot(0);
    s.emoji = fontEmoji.slot(0);
    s.mono = fontMono.slot(0);
    return s;
}

/// Font number `font`'s bytes (Sans for a number past the last).
public uint* fontOf(FontSet s, uint font)
{
    if (font == FontSymbols2) return s.symbols2;
    if (font == FontEmoji) return s.emoji;
    if (font == FontMono) return s.mono;
    return s.sans;
}

public FontFaces fontFaces(FontSet s)
{
    FontFaces faces;
    faces.sans = fontFace(s.sans);
    faces.symbols2 = fontFace(s.symbols2);
    faces.emoji = fontFace(s.emoji);
    faces.mono = fontFace(s.mono);
    return faces;
}

public FontFace fontFaceOf(FontFaces faces, uint font)
{
    if (font == FontSymbols2) return faces.symbols2;
    if (font == FontEmoji) return faces.emoji;
    if (font == FontMono) return faces.mono;
    return faces.sans;
}

/// Characters that are drawn as nothing and take no room: variation selectors, ZWSP, ZWNJ, ZWJ, word joiner, BOM, and the
/// tag characters of flag sequences.
bool fontIgnorable(uint cp)
{
    return (cp >= 0xFE00 && cp <= 0xFE0F) || (cp >= 0x200B && cp <= 0x200D) || cp == 0x2060 || cp == 0xFEFF
        || (cp >= 0xE0100 && cp <= 0xE01EF) || (cp >= 0xE0020 && cp <= 0xE007F);
}

/// The font and glyph that draw code point `cp`, followed by `next` (0 at the end): uint2(font, glyph). U+FE0F after it asks
/// for the emoji, U+FE0E for a text font's. A character drawn as nothing gives uint2(FontNone, 0); one no font has gives
/// Sans's missing-glyph box, uint2(FontSans, 0).
public uint2 fontFallback(FontSet fonts, FontFaces faces, uint cp, uint next)
{
    if (fontIgnorable(cp)) return uint2(FontNone, 0);
    // One font number a nibble, the first tried lowest.
    uint order = next == 0xFE0F ? 0x3102 : next == 0xFE0E ? 0x2310 : 0x3210;
    for (uint k = 0; k < FontCount; k++) {
        uint font = (order >> (4 * k)) & 15;
        uint gid = fontGlyph(fontOf(fonts, font), fontFaceOf(faces, font), cp);
        if (gid != 0) return uint2(font, gid);
    }
    return uint2(FontSans, 0);
}
