module ide.components;

/// What a click on this widget asks the host to do (ide.events), and with what (a float, sent as asuint).
public component Asks { uint verb; float with; }
/// A menu whose choices its own panel handles, so ide.requests doesn't send them.
public tag OwnMenu;
/// A widget where the host draws a picture of its own (the game, a panel still drawn on the CPU): ide.layout sends where it
/// was laid out in idePlaces[panel].
public component HostPlace { uint panel; }
