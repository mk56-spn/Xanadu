module learn.rich_text.fonts;

// PANEL 7: the real font. Text starts in the engine's built-in mono strip. [font=sans] switches to Source
// Sans, drawn from its real outlines, with kerning, ligatures and combining marks done on the GPU. That face
// is variable, so [weight=N] picks any weight from 200 (thin) to 900 (black); [b] is just weight 700.
// Accents, Greek and Cyrillic come out of the same font; what Sans lacks (arrows, chess, emoji) falls back to
// Symbols 2 and Emoji, and [font=code] is JetBrains Mono's outlines. In a string, bytes are UTF-8 (written as \x escapes here).
string TourFonts =
    "[font=sans][size=28][b][color=gold]7. The real font[/color][/b][/size]\n"
    "[weight=200]thin 200[/weight] [weight=400]regular 400[/weight] [weight=600]semi 600[/weight] "
    "[weight=900]black 900[/weight]\n"
    "Ligatures: office, difficult, stuff, \xef\xac\x81ne. Kerning: AVATAR, WAVE, Ty.\n"
    "Accents: cafe\xcc\x81, Ti\xe1\xba\xbfng Vi\xe1\xbb\x87t, na\xc3\xafve, \xc3\xa5ngstr\xc3\xb6m\n"
    "Other scripts: \xce\x91\xcf\x81\xcf\x87\xce\xae, \xd0\x96\xd0\xb8\xd0\xb7\xd0\xbd\xd1\x8c\n"
    "[outline=#000 width=0.1][color=#ffef9a]effects[/color][/outline] [glow=#4cf][color=#bff]still work[/color][/glow] "
    "[weight=300]on[/weight] [weight=800]curves[/weight]\n"
    "Fallback: \xe2\x99\x9e \xe2\x98\x85 \xf0\x9f\x9a\x80 \xf0\x9f\x90\x89 [glow=#f8c]\xe2\x9d\xa4\xef\xb8\x8f[/glow] "
    "[font=code][color=#9fe]let x = a != b;[/color][/font]";
