module ide.events;

// The IDE's events (Docs/engine.md §1.4).

/// What the host should do. Must match IdeCodeRequestKind in the host (IdeCodeChromeLink.cs).
public enum RequestKind { ShowTab, CloseTab, Split, CloseView };

/// A request to the host, sent by ide.requests. `buttons` is the pointer buttons of the click, `target` is view << 8 | tab.
public event Request { RequestKind kind; uint buttons; uint target; }
