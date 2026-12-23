title: Entities and components
shelf: The language
order: 20
about: An entity is a thing in your game. Its components are what it has: a size, a speed, a colour.
find: component entity tag data field struct store value property state object thing add remove relation

An entity is a thing in your game: a note, a button, a bullet. On its own it is only a number. What it is like comes from its components, and each component holds one kind of fact.

example: components | Drag the 90 to change the middle one's size. | 90

All three are made from the same prefab. The first and last have their own `Paint`, and the middle one has its own `Size` and is `Glowing`.

# Declaring them

- component Size { float width = 40; } | A fact with fields. The value after the = is what it starts with.
- tag Glowing; | A fact with no fields: an entity has it, or it doesn't.

Name a component after what it holds, not after who has it. A `Size` can go on anything, so every system that works with sizes works on everything that has one.

# Changing what an entity has

- cmd.Add(e, Size(90), Glowing); | Gives it components and tags. One it has already gets the new value.
- cmd.Remove(e, Glowing); | Takes them away.
- cmd.Set(e, Glowing, lit); | Gives it the tag if lit is true, and takes it away if not.
- cmd.Delete(e); | Deletes the entity.

# When it goes wrong

mistake: cmd.Spawn(Dot, Size(90), Glowing); => cmd.Spawn(Dot, Size(90), Shining);
> Start: cmd.Spawn takes components, tags and relations: Shining is not one

Every component and tag has to be declared, in this file or in one it uses. Check the spelling, or add `tag Shining;`.

next: systems | Doing something to everything that has a component.
next: prefabs | Naming a set of components, to make many things alike.
