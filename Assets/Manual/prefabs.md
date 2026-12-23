title: Prefabs
shelf: The language
order: 40
about: A named set of components, to make many entities alike.
find: prefab spawn create make instance template copy base inherit new entity blueprint

A prefab names a set of components and their values, so you can make the same kind of thing again and again.

example: prefabs | Drag the 4 to change how fast the joker sways. | 4

`Joker : Card` has everything a `Card` has, and a `Turn` as well. So everything that works on cards works on the joker: `CardLook` draws all three.

# Making things

- cmd.Spawn(Card); | Makes one.
- cmd.Spawn(Card, DrawRect(...)); | Makes one with a value of its own in place of the prefab's.
- Entity e = cmd.Spawn(Card); | Makes one and keeps it, to give more commands about it.
- cmd.SpawnChild(parent, Card); | Makes one that belongs to another entity.

A prefab's name also works in a system's parameters. `Card` there means "was made from Card, or from a prefab built on it".

# When it goes wrong

mistake: prefab Joker : Card { Turn(4); } => prefab Joker : Card { Turn.speed = 4; }
> expected ';'

A prefab lists components, not fields. Give the component its values in brackets: `Turn(4)`.

next: components | What goes in a prefab.
next: systems | Doing something to everything a prefab made.
