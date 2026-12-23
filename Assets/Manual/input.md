title: Read the keys and the mouse
shelf: How do I
order: 130
about: Ask whether a key is held or was just pressed, and where the pointer is.
find: input key keys keyboard mouse pointer click button press touch arrow control steer cursor drag

Write `using engine.input;` at the top of the file. Then any system can ask.

example: input | Click on it, then use the left and right arrows, or hold the mouse button. | 240

# What you can ask

- keyHeld(KeyLeft) | Whether the key is down now.
- keyPressed(KeySpace) | Whether it went down this frame.
- Pointer.position | Where the pointer is, in pixels.
- Pointer.held | Which mouse buttons are down. 0 is none.

A game that judges how well you hit a note needs more than "this frame". Look at the key events in `engine.input`, which say how long ago the key went down.

# When it goes wrong

mistake: using engine.input; => 
> ?

The names come from `engine.input`. Without the line at the top, nothing knows them.

next: move | What to do with the answer.
next: beat | Judging a press against the music.
