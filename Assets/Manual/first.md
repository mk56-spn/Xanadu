title: Your first program
shelf: The language
order: 10
about: A whole program: something to draw, a frame that moves it, and what it looks like.
find: start begin beginner hello tutorial introduction learn overview new draw circle ball helper function

A program makes things, moves them every frame, and says what they look like. This one makes a ball, swings it, and draws it round.

example: first | Drag the 120 to swing it wider. | 120

# Read it from the top

- prefab Ball | What a ball is made of: a rectangle to draw in, and an order to draw it.
- void Start() | Runs once, when the program begins. It makes one ball.
- void Frame() | Runs every frame. It lists what happens, in order.
- void Swing(...) | A system: it runs for every ball, and changes where its rectangle is.
- colour BallLook(...) | A look: it works out the colour of each pixel in the rectangle.

`DrawRect` holds the left edge, the top edge, the width and the height, in pixels. `time` is the seconds since the program began, and `dt` is the seconds since the last frame.

# When it goes wrong

mistake: void Swing(ref DrawRect r, Ball) => void Swing(DrawRect r, Ball)
> Swing: r is only read, so what is written to it is lost: to write it, take 'ref DrawRect r'

Swing changes the rectangle, so it has to ask for it with `ref`. Without that it gets a copy, and what it writes would be thrown away.

mistake:     Swing(); => 
> Swing is shaped like a system but no list calls it, so it would never run

Nothing runs unless `Frame` calls it, or something `Frame` calls does. Put `Swing();` back in the list.

next: components | What things are made of, and how to add something of your own.
next: systems | How a function comes to run for every ball at once.
