// The canvas each frame: changed slots into the trees, every drawn slot placed, what the pointer is over found, then every instance's primitives;
// drawn onto the frame by the pre-pass and the ordered runs, each at the places the host gives it.
void graph()
{
    patchNodes();
    resolve();
    clearHits();
    findHits();
    nameHits();
    expand();
    prepass(frame);
    ordered(frame);
}
