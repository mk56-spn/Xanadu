module ide.singletons;

/// The requests sent so far, the newest of the host's asks heard, and a panel the host asked to show (its number + 1, or 0).
public singleton RequestState { uint count; uint heard; uint panelAsked; }
