module ide.components;

/// What a click on this widget asks the host to do (ide.events), and with what (a float, sent as asuint).
public component Asks { uint verb; float with; }
/// A menu whose choices its own panel handles, so ide.requests doesn't send them.
public tag OwnMenu;
