module bench_text_fx;

// 400 lines of rich text on fire, waving: the same words in the same places as the other bench_text worlds (Docs/xslang/reactive-ui.md §2).
using engine.rich.rich as rich;
uniform float benchPad = 0;
prefab Words : rich.RichText { DrawOrder(2); }
prefab Sky { FillsTarget; DrawOrder(0); }
singleton Background : Sky { }
void Start() { Make(); }
[Threads(400)] void Make(uint i) { float4 at = float4(20 + 235 * float(i % 8), 10 + 21 * float(i / 8), 230, 20); cmd.Spawn(Words, rich.markup("[wave amp=3][fire]Quick brown foxes jump[/fire][/wave]"), rich.RichStyle(size: 16), DrawRect(at)); }
void Frame() { rich.Update(); Pad(); }
singleton Held { float v; }
void Pad() { Held.v = benchPad; }
colour SkyLook(Background, Pixel px) { return float4(0.03, 0.04, 0.09, 1); }
