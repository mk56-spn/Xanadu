title: Keep time with the music
shelf: How do I
order: 140
about: Work the beat out from where the song is.
find: beat music time timing rhythm song tempo bpm sync sound audio play pulse judge note

Work the beat out from where the song is. Never add up frames: a little is lost each time, and after a minute it shows.

example: beat | Drag the 120 to change the tempo. | 120

This example has no song, so it uses `time`. In a game, use `Music.position` from `engine.sound`, which is where you hear the song being:

- float beats = Music.position * 120 / 60; | How many beats have gone by.
- floor(beats) | Which beat this is.
- frac(beats) | How far it is to the next one, from 0 to 1.

# Judging a press

- press.songTime | Where the song was when the key went down. `press` is a `KeyPress` from `engine.input`.
- isInSong(press.songCommand) | Whether that is a time in this song. It isn't for a press from just before the song started or jumped.

A press happens between frames. Asking where the song was at the press, not now, is what makes the timing fair. A `KeyRelease` says the same of a key let go, for notes that are held.

next: input | Finding out that a key was pressed.
next: events | Telling the rest of the game that a note was hit.
