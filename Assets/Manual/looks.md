title: Drawing with looks
shelf: The language
order: 60
about: A function that works out the colour of one pixel of an entity.
find: draw drawing look colour color pixel shader picture image shape circle glow blend transparent layer order

A look works out the colour of one pixel. It runs for every pixel in the rectangle of every entity that has what it asks for. You don't call it: it draws after `Frame`.

example: looks | Drag the 12 to change how far the glow reaches. | 12

It gives back a colour: red, green, blue, and how solid it is, each from 0 to 1. `px.local` is where the pixel is, in pixels from the middle of the entity, so `length(px.local)` is how far out it is. That makes circles easy.

# What an entity needs to be drawn

- DrawRect(float4(x, y, w, h)) | Where it is and how big, in pixels from the top left.
- DrawOrder(1) | What is on top: a higher number is drawn later.

# How it lands on what is behind

- (nothing) | Mixed in, as solid as the fourth number says.
- [Blend(Add)] | Added, for light and sparks.
- [Blend(Multiply)] | Multiplied, for shadows.
- [Opaque] | Covers what is behind it. The cheapest.

# When it goes wrong

mistake: float d = length(px.local) - 90; => float d = length(px.local) - 90; cmd.Delete(e);
> MoonLook: a look only draws: cmd.Delete belongs in a system

A look only draws. It can't give commands or change anything. Do that in a system.

next: words | Drawing text, which the engine does for you.
next: slow | Big looks cost the most. How to see what each one takes.
