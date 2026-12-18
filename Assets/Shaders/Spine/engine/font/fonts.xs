module engine.font.fonts;
use engine.font.sfnt;

// The engine's fonts, each a file's bytes on the GPU. A font is named in a glyph key by its number here (fontKey keeps
// 6 bits of it), and the numbers are also the fallback order: a code point is drawn by the first font that has it.
public const uint FontSans = 0u;
public const uint FontSymbols2 = 1u;
public const uint FontEmoji = 2u;
public const uint FontMono = 3u;
public const uint FontCount = 4u;

/// Source Sans 3, variable (wght 200..900): Latin, Greek, Cyrillic, Vietnamese, with kerning, ligatures and marks.
public pool Buffer fontSans[1] { type: uint, rows: 262144, bytes: "Fonts/SourceSans3-Variable.ttf" };
/// Noto Sans Symbols 2 (static): arrows, chess, cards, dominoes, braille, shapes, technical and legacy computing signs.
public pool Buffer fontSymbols2[1] { type: uint, rows: 172032, bytes: "Fonts/NotoSansSymbols2-Regular.ttf" };
/// Noto Emoji (static, monochrome outlines, 2048 units to the em): glyphs of up to 2479 points, so stream.xs decodes it.
public pool Buffer fontEmoji[1] { type: uint, rows: 229376, bytes: "Fonts/NotoEmoji-Regular.ttf" };
/// JetBrains Mono (static): code, with its ligatures (reached through GSUB, or by glyph id).
public pool Buffer fontMono[1] { type: uint, rows: 73728, bytes: "Fonts/JetBrainsMono-Regular.ttf" };

// Picking a font by number. Helpers can't name pools (only system bodies are lowered), so a system body gathers the
// fonts' pointers once and hands the set to helpers:
//
//     FontSet fonts = fontSet(fontSans.slot(0u), fontSymbols2.slot(0u), fontEmoji.slot(0u), fontMono.slot(0u));
//     uint* f = fontOf(fonts, font);              // one font's bytes, by number
//     FontFaces faces = fontFaces(fonts);         // every font's face, read from its table directory
//     FontFace face = fontFaceOf(faces, font);

/// Every engine font's bytes, by number.
public struct FontSet {
    uint* sans;
    uint* symbols2;
    uint* emoji;
    uint* mono;
};

/// Every engine font's face, by number.
public struct FontFaces {
    FontFace sans;
    FontFace symbols2;
    FontFace emoji;
    FontFace mono;
};

public FontSet fontSet(uint* sans, uint* symbols2, uint* emoji, uint* mono)
{
    FontSet s;
    s.sans = sans; s.symbols2 = symbols2; s.emoji = emoji; s.mono = mono;
    return s;
}

/// Font number `font`'s bytes (Sans for a number past the last).
uint* fontOf(FontSet s, uint font)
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

/// Font number `font`'s face (Sans for a number past the last).
FontFace fontFaceOf(FontFaces faces, uint font)
{
    if (font == FontSymbols2) return faces.symbols2;
    if (font == FontEmoji) return faces.emoji;
    if (font == FontMono) return faces.mono;
    return faces.sans;
}
