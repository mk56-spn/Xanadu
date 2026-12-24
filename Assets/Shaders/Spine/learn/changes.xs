module learn.changes;
using engine.input;
using engine.text as text;

// Two ways to do no more than there is to do (Docs/xslang/frame-lists.md §7.9), on 14,400 tiles. A tile the light passes gets a new level, and
// only those tiles run Light, which starts their Glow. A Glow that has died away switches itself off: its tile stops fading and being
// drawn bright, and stays where it is in memory. The numbers above are how many tiles each system ran for in this frame.

const uint Across = 160, Down = 90;
const float Size = 12;

component Tile { uint2 cell; uint level; }
[CanSwitch] component Glow { float left; float3 colour; }
prefab Screen { FillsTarget; DrawOrder(0); }
singleton Background : Screen { }
prefab Readout : text.TextLine { DrawRect(float4(40, 20, 1840, 40)); DrawOrder(5); }
singleton Ran { uint lit; uint fading; }
singleton Shown { uint lit; uint fading; }

void Start() { MakeTiles(); MakeText(); }
[Threads(Across * Down)] void MakeTiles(uint i)
{
    uint2 cell = uint2(i % Across, i / Across);
    cmd.Spawn(Tile(cell, 0), Glow(0, float3(0, 0, 0)), DrawRect(float4(cell * Size + 1, Size - 2, Size - 2)), DrawOrder(1));
}
void MakeText() { cmd.Spawn(Readout, text.makeText("", 22)); }

void Frame() { Clear(); Sweep(); Light(); Fade(); Keep(); Write(); text.Layout(); }

void Clear() { Ran.lit = 0; Ran.fading = 0; }

/// The light goes round by itself, and the mouse is another. A tile's level is written each frame, and is new only when it differs.
void Sweep(ref Tile t)
{
    float2 at = (t.cell + 0.5) * Size, middle = float2(960, 560);
    float2 lamp = middle + float2(cos(gameTime * 0.9) * 700, sin(gameTime * 1.7) * 330);
    float near = min(length(at - lamp), length(at - Pointer.position * 1080 / screenSize.y));
    t.level = near < 110 ? 1 + uint(near / 28) : 0;
}

void Light(Entity e, [Changed] in Tile t)
{
    Ran.lit++;
    if (t.level == 0) return;
    *at<Glow>(e) = Glow(1, lerp(float3(1, 0.75, 0.35), float3(0.35, 0.55, 1), t.level / 4.0));
    switchOn<Glow>(e);
}

void Fade(Entity e, ref Glow g)
{
    Ran.fading++;
    g.left -= dt * 0.7;
    if (g.left <= 0) switchOff<Glow>(e);
}

void Keep() { Shown.lit = Ran.lit; Shown.fading = Ran.fading; }

void Write(ref text.Text t)
{
    text.textClear(t);
    text.textAdd(t, "Of 14400 tiles    new level: ");
    text.textAdd(t, Shown.lit);
    text.textAdd(t, "    glowing: ");
    text.textAdd(t, Shown.fading);
}

colour BackgroundLook(Background, Pixel px) { return float4(0.03, 0.035, 0.05, 1); }
colour GlowLook(in Glow g, Pixel px) { return float4(g.colour * (0.1 + 0.9 * g.left * g.left), 1); }
