module learn.rich_text.typewriter;

// PANEL 5: the typewriter. Give an entity a `cps` (characters a second) and its text types itself in, one
// glyph at a time, ticking a sound for each if it has a `voice` (both set in tour.xs; click the text to skip
// to the end). Inside the markup you steer the typing:
//   [speed=N]      change the characters a second from here on
//   [wait=S]       pause S seconds
//   [reveal=X]     how each letter appears: drop, fade, pop or type (the default is pop)
string TourTypewriter =
    "[size=30][b][color=gold]5. Typewriter[/color][/b][/size]\n"
    "This text types itself, with a tick for each letter. [wait=0.6]A pause with [wait=0.8]wait. "
    "[speed=10]Now slowly, [speed=90]and now quickly![/speed]\n"
    "[reveal=drop]dropping in, [/reveal][reveal=fade]fading in, [/reveal][reveal=type]and plain typing.[/reveal]";
