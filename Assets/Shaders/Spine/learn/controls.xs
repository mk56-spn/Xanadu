module learn.controls;
using engine.actions as actions;
using engine.text as text;
using ui.key_rows as keys;
using ui.ui2d as ui;
using ui.theme;

// engine.actions and the screen where the player chooses their keys. The ring on the left moves and strikes by whatever keys are chosen on the
// right; what is chosen is there again the next time. A key held while its bind is changed lets go.

actions Move { Left: KeyF, KeyLeft, LeftStickLeft; Right: KeyJ, KeyRight, LeftStickRight; Up: KeyK, KeyUp, LeftStickUp; Down: KeyL, KeyDown, LeftStickDown; }
actions Strike { FirstArm: KeyS, PadWest; SecondArm: KeySpace, PadSouth; ThirdArm: KeyD, PadEast; }
actions General { Centre: KeyC; Faster: Ctrl + KeyUp; Slower: Ctrl + KeyDown; }

const float Reach = 330;

singleton Runner { float2 position; float speed = 1; float3 struck; }
prefab Screen { FillsTarget; DrawOrder(0); }
singleton Background : Screen { }
singleton Window : ui.Column { ui.Box(float2(900, 900), 20); ui.Stack(ui.Vertical, 10); ui.Style(ThemeSurface, ThemeText, 12); ui.Position(float2(960, 90)); }
singleton Buttons : ui.Row { ui.Stack(ui.Horizontal, 8, 0.5); }

void Start()
{
    cmd.SpawnChild(Window, ui.Label, text.makeText("Keys", 30), ui.Box(float2(0, 44)));
    cmd.SpawnChild(Window, keys.KeyList);
    cmd.AddChild(Window, Buttons);
    cmd.SpawnChild(Buttons, keys.KeyNote, ui.Grow(1));
    cmd.SpawnChild(Buttons, keys.ResetAllButton, ui.buttonText("Reset all", 15));
}

void Frame()
{
    ui.HandleInput();
    keys.HandleInput();
    MoveRunner();
    ui.Layout();
}

void MoveRunner()
{
    if (actions.pressed(General.Centre)) Runner.position = float2(0, 0);
    if (actions.pressed(General.Faster)) Runner.speed = min(Runner.speed * 1.5, 5);
    if (actions.pressed(General.Slower)) Runner.speed = max(Runner.speed / 1.5, 0.2);
    float2 to = Runner.position + actions.direction(Move.Left, Move.Right, Move.Up, Move.Down) * 600 * Runner.speed * dt;
    Runner.position = to * min(1, Reach / max(length(to), 1));
    float3 now = float3(actions.pressed(Strike.FirstArm) ? 1 : 0, actions.pressed(Strike.SecondArm) ? 1 : 0, actions.pressed(Strike.ThirdArm) ? 1 : 0);
    Runner.struck = max(Runner.struck * exp(-6 * dt), now);
}

float ring(float2 p, float radius, float width) { return saturate(width - abs(length(p) - radius) + 0.5); }

colour BackgroundLook(Background, Pixel px)
{
    float2 p = px.uv * screenSize * 1080 / screenSize.y - float2(480, 540), q = p - Runner.position;
    float3 c = lerp(float3(0.05, 0.055, 0.08), float3(0.09, 0.08, 0.13), px.uv.y);
    c = lerp(c, float3(0.2, 0.21, 0.28), ring(p, Reach + 60, 1.5));
    for (uint i = 0; i < 3; i++) {
        float turn = -2.0944 * (float(i) + 0.75), hit = Runner.struck[i];
        float2 way = float2(cos(turn), sin(turn));
        float along = clamp(dot(q, way), 30, 60 + 110 * hit);
        c = lerp(c, lerp(float3(0.35, 0.4, 0.55), float3(1, 0.8, 0.35), hit), saturate(7 + 6 * hit - length(q - way * along)));
    }
    c = lerp(c, float3(0.93, 0.95, 1), ring(q, 34, 5));
    return float4(c, 1);
}
