module bench_text_plain;

// 400 plain lines, engine.text: the same words in the same places as the other bench_text worlds (Docs/xslang/reactive-ui.md §2).
using engine.text as text;
uniform float benchPad = 0;
prefab Words : text.TextLine { DrawOrder(2); }
prefab Sky { FillsTarget; DrawOrder(0); }
singleton Background : Sky { }
void Start() { Make(); }
[Threads(400)] void Make(uint i) { float4 at = float4(20 + 235 * float(i % 8), 10 + 21 * float(i / 8), 230, 20); cmd.Spawn(Words, text.makeText("Quick brown foxes jump", 16), DrawRect(at)); }
void Frame() { text.Layout(); Pad(); }
singleton Held { float v; }
void Pad() { Held.v = benchPad; }
colour SkyLook(Background, Pixel px) { return float4(0.03, 0.04, 0.09, 1); }
