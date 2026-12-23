module engine.state;

// Helpers for tracking state changes across frames.

/// Returns true and updates `last` when `now` differs from `last`.
public bool changed(inout uint last, uint now) { if (last == now) return false; last = now; return true; }
public bool changed(inout int last, int now) { if (last == now) return false; last = now; return true; }
public bool changed(inout float last, float now) { if (last == now) return false; last = now; return true; }
public bool changed(inout bool last, bool now) { if (last == now) return false; last = now; return true; }
public bool changed(inout Entity last, Entity now) { if (last.id == now.id && last.gen == now.gen) return false; last = now; return true; }
public bool changed(inout uint2 last, uint2 now) { if (all(last == now)) return false; last = now; return true; }
public bool changed(inout float2 last, float2 now) { if (all(last == now)) return false; last = now; return true; }
