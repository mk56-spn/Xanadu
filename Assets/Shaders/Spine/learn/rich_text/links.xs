module learn.rich_text.links;

// PANEL 6: links. [link=N] ... [/link] makes a clickable span; N is a number you choose (1, 2, 3 ...). The
// engine lights up and underlines the one under the pointer. When one is clicked, the text's `RichState`
// component gets `clicked = N` (0 means none yet). Any system can read that, and this tour does: it writes a
// second line of markup saying which was chosen (the bottom of tour.xs).
string TourLinks =
    "[size=30][b][color=gold]6. Links[/color][/b][/size]\n"
    "[link=1][icon=arrow] Take the left door[/link]\n"
    "[link=2][icon=arrow] Take the right door[/link]\n"
    "[link=3][icon=arrow] [glitch]Wake up[/glitch][/link]";

// The line that answers the click. It starts as a prompt; once a link is clicked the tour writes the head, the
// link's number and the tail one after the other, so the status is ordinary markup too.
string TourLinksPrompt = "[color=gray][i]click a link above[/i][/color]";
string TourLinksHead = "[color=gray]you chose link [/color][b][color=gold][pulse]";
string TourLinksTail = "[/pulse][/color][/b]";
