title: The frame
shelf: The language
order: 50
about: The list of what happens in a frame, from top to bottom.
find: frame order list start when run first after before pause stop condition if switch state screen loop

`Frame` is a list. It names what happens in a frame, and it happens in that order. When a line ends, everything it did is there for the next one.

example: frame | It stops and goes on by itself. Drag the 1.5 to change the speed. | 1.5

Here `Turn` is skipped while the game is stopped, but `PlaceHand` still runs. That is all a pause is.

# What a list can hold

- Turn(); | Runs a system, or another list.
- if (Game.stopped) Show(); | Runs it only when that is so. An else works too.
- switch (Game.screen) { ... } | Runs one of several lists, for a game with screens.
- for (uint i = 0; i < 4; i++) Step(i); | Runs it that many times. The limit is a plain number.

A list only calls. Work goes in a system, and the list calls that.

`Start` runs once before the first frame. Input is ready before `Frame` begins, and the looks draw after it ends.

# When it goes wrong

mistake:     PlaceHand(); =>     PlaceHand(); Game.angle = 0;
> Turn is shaped like a system but no list calls it, so it would never run

The message names `Turn`, but the fault is the `Game.angle = 0;` in `Frame`. With code in it `Frame` isn't a list any more, so nothing it names would run. Put the line in a function of its own, and call that.

next: systems | What the lines of the list do.
next: looks | What happens after the list ends.
