module learn.rich_text.sizes;

// PANEL 2: sizes, superscript, subscript, alignment and wrapping.
//
// [size=N] sets the letter height in pixels until it closes. A line is as tall as its tallest letter, and small
// words sit on the same baseline as big ones. [sup] and [sub] shrink the text and lift or drop it.
//
// Alignment tags apply to a whole paragraph: [left], [center], [right] and [justify] (which stretches the
// spaces so both edges are straight). [indent=N] pushes a block in by N pixels and [*] starts a hanging bullet.
string TourSizes =
    "[size=30][b][color=gold]2. Size and layout[/color][/b][/size]\n"
    "[size=16]small[/size] [size=22]medium[/size] [size=34]big[/size] [size=22]baseline[/size]\n"
    "E = mc[sup]2[/sup], H[sub]2[/sub]O, x[sup]n[/sup][sub]i[/sub]\n"
    "[center]centred[/center]\n"
    "[right]right[/right]\n"
    "[justify]Justified text spreads its spaces so that every full line touches both edges of the box.[/justify]\n"
    "[indent=24][*]a bullet\n[*]another, long enough to wrap and hang under its own first word[/indent]";
