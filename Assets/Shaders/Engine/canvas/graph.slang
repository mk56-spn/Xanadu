// The canvas each frame (rows.slang): every row's box, place and place in its tree laid out (layout.slang), each turned
// into an instance (resolve); what the pointer is over found (hits); then every
// instance's primitives (expand), drawn onto the frame by the pre-pass and the ordered runs.
void graph()
{
    layOut();
    resolve();
    clearHits();
    findHits();
    nameHits();
    pointAt();
    expand();
    prepass(frame);
    ordered(frame);
}
