title: Draw words
shelf: How do I
order: 150
about: Make an entity from TextLine, and set its words whenever they change.
find: text word words write draw letter font label title number string show score print

Make an entity from `text.TextLine`, with its words in `text.makeText`. To change them later, empty the text and add to it.

example: words | Drag the 48 to change the size of the letters. | 48

`text.Layout()` at the end of `Frame` works out where each letter goes. Without it the words don't show.

# Changing the words

- text.setText(e, "Ready"); | Replaces the words.
- text.textClear(t); | Empties them, to put several parts together.
- text.textAdd(t, "Score "); | Adds words.
- text.textAdd(t, Score.points); | Adds a number.

One text holds 64 letters.

next: menu | Words you can press.
next: singletons | Keeping the number the words show.
