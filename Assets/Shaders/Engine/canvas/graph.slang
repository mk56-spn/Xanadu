// The canvas each frame, as systems: every row's local place made from its components (compose), every drawn row
// placed in its tree (place), turned into an instance (resolve),
// what the pointer is over found (hits), then every instance's primitives (expand); drawn onto the frame by the
// pre-pass and the ordered runs, each at the places the host gives it.
void graph()
{
    compose();
    place();
    resolve();
    clearHits();
    findHits();
    nameHits();
    expand();
    prepass(frame);
    ordered(frame);
}
