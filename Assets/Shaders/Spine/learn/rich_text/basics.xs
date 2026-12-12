module learn.rich_text.basics;

// PANEL 1: plain text, bold, italic and colour.
//
// Rich text is just a string with [tags] in it. A tag opens a style, and [/tag] closes it again. Anything
// outside a tag is plain text. A new line in the string ("\n") is a new line on screen, and the text wraps by
// itself when it reaches the edge of its box.
//
// The string below is ordinary shader text: a name, `=`, the markup in quotes, and a semicolon. The tour copies
// it into the engine's byte pool and makes an entity to draw it (see tour.xs).
string TourBasics =
    "[size=30][b][color=gold]1. Plain text[/color][/b][/size]\n"
    "Text with nothing around it is just text, and it wraps at the edge of its box by itself.\n\n"
    // [b] is bold, [i] is italic, and [u] / [s] underline and strike through.
    "[b]bold[/b], [i]italic[/i], [u]underline[/u], [s]strike[/s]\n"
    // [color=...] takes a name, or #rgb, #rrggbb, or #rrggbbaa (the last two digits are see-through-ness).
    "[color=tomato]a name[/color], [color=#4cf]#4cf[/color], [color=#a8f8]#a8f8[/color]\n"
    // Styles stack. Close them in any order: a close pops back to its own open.
    "[b][i][color=mint]all three at once[/color][/i][/b]";
