title: Commands and events
shelf: The language
order: 70
about: Commands make and delete things. Events tell other systems that something happened.
find: event emit send message signal happen hit collision react trigger command delete destroy delay wait later timer after

An event says that something happened. One system sends it, and any system after it in the frame can answer. It is gone when the frame ends.

example: events | Drag the 900 to change how hard the ball is pulled down. | 900

`Bounce` doesn't know about the floor. It sends `Landed`, and `Flash` runs once for each one sent. You could add a sound or a score to the landing without touching the ball.

# Sending and answering

- event Landed { Entity ball; float speed; } | Declares it, and what it carries.
- cmd.Emit(Landed(e, 3)); | Sends it now.
- cmd.EmitAfter(2, Landed(e, 3)); | Sends it 2 seconds from now.
- void Flash(Landed l) | Runs once for each one sent.
- void Squash(Ball, Landed[] landings) | Runs for each ball that got any.

For the last one, the event's first field has to be the entity it is about.

# When commands happen

A command takes effect when the line of the list that gave it ends. The next line sees it. The system that gave it doesn't.

# When it goes wrong

mistake:     Bounce();\n    Flash(); =>     Flash();\n    Bounce();
> events.Landed: Frame/Flash reads it before Frame/Bounce sends it; every sender runs before the first reader

The system that answers has to come after the one that sends. Swap the two lines in `Frame`.

next: frame | The order that decides who sees what.
next: singletons | Keeping something after the frame ends.
