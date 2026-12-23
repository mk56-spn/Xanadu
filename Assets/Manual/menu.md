title: Build a menu
shelf: How do I
order: 160
about: Put buttons in a column, and answer when one is clicked.
find: menu button ui interface screen click press layout column row list panel widget settings pause

Buttons, columns and the rest come from `ui.ui2d`. A column puts what is in it one under the other, so you never work out where a button goes.

example: menu | Press the buttons. Drag the 10 to change the space between them. | 10

`Press` asks for `PlayButton` and `ui.Clicked[]`, so it runs only in a frame when that button was clicked.

# The parts

- ui.HandleInput(); | At the start of Frame: finds what the pointer is on and what was clicked.
- ui.Layout(); | At the end: puts everything in its place.
- ui.Box(float2(200, 40)) | How big something is.
- ui.Stack(ui.Vertical, 10, 0.5) | One under the other, 10 pixels apart, in the middle.
- ui.Grow(1) | Takes the room that is left.
- cmd.AddChild(Page, PlayButton); | Puts one inside the other.

next: words | The words on the page.
next: frame | Showing the menu instead of the game.
