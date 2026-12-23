title: Systems
shelf: The language
order: 30
about: A function that runs for every entity with the components it asks for.
find: system each every entity all loop function update query filter parameter ref in run iterate foreach

A system is a function that runs once for every entity that has what it asks for. You never write the loop. What it asks for is its parameters.

example: systems | Drag the 60 to change how fast they all fall. | 60

`Fall` asks for a `DrawRect` it can change and a `Speed` it only reads. Six blocks have both, so it runs six times a frame, each time with one block's own values. The graphics card runs them all at once.

# What a parameter can ask for

- in Speed s | The entity has a Speed. You read it.
- ref DrawRect r | It has a DrawRect. You read it and change it.
- Block | It has this tag, or was made from this prefab.
- !Frozen | It does not have this.
- Entity e | The entity itself, to give commands about it.
- Landed[] landings | It got at least one of this event this frame. Here they are.
- Landed l | Runs once for each event instead of for each entity.

With no parameters at all, a system runs once a frame.

# When it goes wrong

mistake:     Fall(); => 
> Fall is shaped like a system but no list calls it, so it would never run

It asks for components like a system, but nothing runs it. Call it in `Frame`, or in a list that `Frame` calls.

mistake: ref DrawRect r, in Speed s => in DrawRect r, in Speed s
> Fall: r is only read, so what is written to it is lost: to write it, take 'ref DrawRect r'

A parameter with `in`, or with nothing before it, is a copy. Write `ref` before the ones you change.

next: frame | The order systems run in, and running some only sometimes.
next: events | Telling another system that something happened.
