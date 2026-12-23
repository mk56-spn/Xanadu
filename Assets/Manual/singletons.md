title: Singletons
shelf: The language
order: 80
about: Something there is only one of, which any code reaches by its name.
find: singleton global variable score state one shared keep remember setting count total

Some things there is only one of: the score, the player's settings, how far the song is. Those are singletons. Any code can use one by its name, without asking for it.

example: singletons | Drag the 0.5 to change how often it counts. | 0.5

`Count` changes the score and `ShowScore` reads it. Neither has it as a parameter.

# Using one

- singleton Score { uint points; } | Declares it. It is there from the start and never goes away.
- Score.points += 10; | Changes it, from any system.
- Score = Score {}; | Sets it back to what it began with.

A system that runs for many entities at once can add to a whole number, as in `Score.points += 10`. It can't do that with a `float`, because they would all write over each other.

# When it goes wrong

mistake: void Count() => void Count(ref Score s)
> Count: singleton Score is reached by its name: write 'Score.field' in the code, and take no parameter for it

A singleton isn't a parameter. Leave it out, and write its name where you use it.

next: components | For what each thing has of its own.
next: frame | Using a singleton to decide what runs.
