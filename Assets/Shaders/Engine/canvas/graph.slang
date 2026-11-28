// The canvas each frame, as systems (rows.slang): every row's place in its parent made from its components (compose),
// then in its tree (place), turned into an instance (resolve); what the pointer is over found (hits); then every
// instance's primitives (expand), drawn onto the frame by the pre-pass and the ordered runs.
void graph()
{
    askNaturally();
    measure();
    placeTops();
    arrange();
    clearLayoutCheck();
    checkLayout();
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
