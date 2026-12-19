module ide.events;

// The IDE's events (Docs/engine.md §1.4). Every press of the IDE's world that the host carries out becomes an Ask,
// which ide.asks numbers into the `ideRequests` outbox.

/// What an ask asks the host to do. The host's IdeCodeVerb holds the same, in the same order.
public enum Verb { ShowTab, CloseTab, Split, CloseView };

/// An ask: its verb, the pointer's buttons, and what with (a code view's tab: the view << 8 | the tab).
public event Ask { Verb verb; uint buttons; uint with; }
