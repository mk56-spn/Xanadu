// The canvas each frame, as systems (rows.slang): every row's box and place laid out (layout.slang), its place in its
// parent made from them and its other components (compose),
// then in its tree (place), turned into an instance (resolve); what the pointer is over found (hits); then every
// instance's primitives (expand), drawn onto the frame by the pre-pass and the ordered runs.
void graph()
{
    askNaturally();
    measure();
    placeTops();
    arrange();
    compose();
    place();
    resolve();
    clearHits();
    findHits();
    nameHits();
    pointAt();
    expand();
    prepass(frame);
    ordered(frame);
}
