module engine.item;

// What every item's look reads beside its own component: the colour it is multiplied by and the size of its unit.
// The CPU writes both for every item it mirrors (GpuBridge); a look hands them to `itemInput(px, colour, unit)`.

/// The item's colour with every modulate over it applied: what its look is multiplied by (`i.colour`).
public component Modulate {
    float4 colour;
}

/// Screen pixels per unit of the item's own sizes (`i.unit`, `unit`), never 0.
public component Unit {
    float pixels;
}
