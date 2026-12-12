module learn.rich_text.looks;

// PANEL 4: looks. These change how the ink is shaded, not where it sits: outlines, shadows, glows and colour.
//   [outline=#colour width=W]   an edge round every letter (W in ems, about 0.1)
//   [shadow=#colour x=X y=Y]    a drop shadow, offset in pixels
//   [glow=#colour]              a soft halo          [neon=#colour]  a halo plus a bright core
//   [gradient=#a to=#b]         one colour sliding into another across the span
//   [rainbow]  [shimmer]        slow colour sweeps   [glitch]  flicker and tearing
//   [bg=#colour]                a highlighter behind the text
string TourLooks =
    "[size=30][b][color=gold]4. Looks[/color][/b][/size]\n"
    "[outline=#c0185a width=0.14][color=#fff0b0]outline[/color][/outline] "
    "[shadow=#000c x=3 y=4][color=#9ef]shadow[/color][/shadow]\n"
    "[glow=#4cf][color=#dff]glow[/color][/glow] "
    "[neon=#ff3fd0][color=#ffd8f6]neon[/color][/neon]\n"
    "[size=30][b][gradient=#ffe27a to=#ff3f8e]gradient[/gradient][/b][/size]\n"
    "[rainbow][b]rainbow[/b][/rainbow] [shimmer][color=gold][b]shimmer[/b][/color][/shimmer]\n"
    "[glitch][color=#8ff]glitch.exe[/color][/glitch]\n"
    "[bg=#ff3d6b66] highlighted [/bg] [bg=#3d9bff66] another [/bg]\n"
    // Looks and motion stack: this is the title of the game's own sample screen.
    "[outline=#1a0b2e width=0.12][wave amp=3][rainbow][b]all together[/b][/rainbow][/wave][/outline]";
