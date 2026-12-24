module learn.debug;
using engine.debug as debug;
using engine.camera as camera;
using engine.place as place;
using engine.input;
using engine.text as text;

// engine.debug: what each fish is doing, drawn by the systems that decide it. An arrow is where it is heading, a line goes to the fish it keeps away
// from, the number is its speed, and a ring stays for a second where it turned back at the edge. Space turns all of it off and on.

const uint Fish = 48;
const float3 Half = float3(860, 440, 0);

component Swim { float3 velocity; uint n; float hue; }
tag Readout;
prefab Swimmer { place.Position; Swim; camera.InWorld(float2(40, 40)); DrawRect; DrawOrder(2); }
prefab Screen { FillsTarget; DrawOrder(0); }
singleton Background : Screen { }
singleton Shoal { float4 at[Fish]; }

void Start() { Build(); Fill(); }
void Build()
{
    cmd.Spawn(camera.FlatCamera, camera.Flat(1.0));
    cmd.Spawn(text.TextLine, Readout, text.makeText("Space turns the marks off and on", 22), DrawRect(float4(40, 20, 1840, 40)), DrawOrder(5));
}
[Threads(Fish)] void Fill(uint i)
{
    float turn = i * 2.399963, away = 60 * sqrt(float(i));
    cmd.Spawn(Swimmer, place.Position(float3(cos(turn) * away * 1.6, sin(turn) * away, 0)), Swim(float3(cos(turn * 3), sin(turn * 3), 0) * (90 + 5 * i), i, frac(i * 0.618)));
}

void FixedStep() { Remember(); Steer(); }
void Frame()
{
    if (keyPressed(KeySpace)) Turn();
    camera.Run();
    ShowEdge();
    text.Layout();
    debug.Draw();
}

void Turn() { debug.Drawing.on = !debug.Drawing.on; }
void Remember(in place.Position p, in Swim s) { Shoal.at[s.n] = float4(p.position, 0); }
void ShowEdge()
{
    debug.box(float3(0, 0, 0), Half * 2, float3(0.4, 0.45, 0.6));
    debug.label(-Half + float3(8, 6, 0), "where they turn back", float3(0.5, 0.55, 0.7));
    debug.plus(float3(0, 0, 0), 24, float3(0.4, 0.45, 0.6));
}

void Steer(ref place.Position p, ref Swim s)
{
    float nearest = 1e9;
    float3 other = p.position;
    for (uint i = 0; i < Fish; i++) {
        float3 to = Shoal.at[i].xyz - p.position;
        if (i != s.n && length(to) < nearest) { nearest = length(to); other = Shoal.at[i].xyz; }
    }
    if (nearest < 90) {
        s.velocity -= normalize(other - p.position) * dt * 160;
        debug.line(p.position, other, float3(0.95, 0.35, 0.3), 1.5);
    }
    float speed = clamp(length(s.velocity), 80, 320);
    s.velocity = normalize(s.velocity) * speed;
    p.position += s.velocity * dt;
    if (any(abs(p.position) > Half)) {
        for (uint axis = 0; axis < 3; axis++) if (abs(p.position[axis]) > Half[axis]) s.velocity[axis] = -sign(p.position[axis]) * abs(s.velocity[axis]);
        p.position = clamp(p.position, -Half, Half);
        debug.circle(p.position, 36, float3(1, 0.8, 0.3), 2, 1);
    }
    debug.arrow(p.position, p.position + s.velocity * 0.4, float3(0.45, 0.85, 0.6));
    debug.label(p.position + float3(20, 14, 0), "", speed, 0, float3(0.85, 0.88, 0.95), 16);
}

colour BackgroundLook(Background, Pixel px) { return float4(0.035, 0.045, 0.07, 1); }
colour SwimmerLook(in Swim s, Pixel px)
{
    float3 c = 0.55 + 0.35 * cos(6.28 * (s.hue * 0.3 + 0.5 + float3(0, 0.1, 0.25)));
    float cover = saturate(12.5 - length(px.local));
    return float4(c, cover);
}
