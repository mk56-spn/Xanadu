module learn.rich_text.motion;

// PANEL 3: motion. Every effect moves letters, one by one, on the GPU, so a screenful costs nothing.
//
// Each takes optional numbers after its name: amp= is how far it moves (pixels) and freq= how fast it cycles
// (per second). Leave them off and you get a sensible default.
//   [wave]     letters ride a sine wave        [shake]   nervous jitter
//   [tornado]  letters circle                  [swing]   letters rock side to side
//   [bounce]   hops                            [pulse]   grows and shrinks
//   [spin]     turns (best on an [icon=...] or a single letter)
string TourMotion =
    "[size=30][b][color=gold]3. Motion[/color][/b][/size]\n"
    "[wave amp=6 freq=2]wave amp=6 freq=2[/wave]\n"
    "[wave amp=3 freq=6]wave amp=3 freq=6[/wave]\n"
    "[shake amp=2]shake, jittery[/shake]\n"
    "[tornado amp=4]tornado, around and around[/tornado]\n"
    "[swing]swing, side to side[/swing]\n"
    "[bounce amp=5]bounce, hop hop hop[/bounce]\n"
    "[pulse]pulse, breathing in and out[/pulse]\n"
    // Effects combine like any other tags.
    "[spin freq=1][icon=star][/spin] [spin freq=2][icon=heart][/spin] [wave][color=cyan]and[/color][/wave] "
    "[shake amp=1][bounce][color=orange]mixed[/color][/bounce][/shake]";
