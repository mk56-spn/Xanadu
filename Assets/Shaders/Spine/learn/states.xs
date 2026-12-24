module learn.states;
using engine.input;
using engine.text as text;

// A menu, a game and a pause, as states. Space starts the game; in it P pauses and S slows time. After 20 bounces it is over.
// The balls bounce in FixedStep, so they stop with the game's clock; the spinner is drawn by the real time and never stops.

state Screen { Menu, Playing, Over }
state Pause in Screen.Playing { Running, Paused }

component Ball { float2 at; float2 speed; }
component Turning { float rate; }
prefab BallShape { Ball; DrawRect; DrawOrder(2); During(Screen.Playing); }
prefab Words : text.TextLine { DrawOrder(3); }
prefab Spinner { Turning(2.0); DrawRect(float4(1760, 60, 100, 100)); DrawOrder(4); }
singleton Wall { FillsTarget; DrawOrder(0); }

singleton Score { uint bounces; }

const float Radius = 34;
const float4 Room = float4(260, 240, 1660, 940);

void Start() { SpawnSpinner(); }
void SpawnSpinner() { cmd.Spawn(Spinner); }

void FixedStep() { MoveBalls(); EndGame(); }

void MoveBalls(ref Ball b)
{
    b.speed.y += 1500 * dt;
    b.at += b.speed * dt;
    if (b.at.x < Room.x + Radius || b.at.x > Room.z - Radius) { b.speed.x = -b.speed.x; b.at.x = clamp(b.at.x, Room.x + Radius, Room.z - Radius); }
    if (b.at.y > Room.w - Radius && b.speed.y > 0) { b.speed.y = -1150; Score.bounces++; }
}

void EndGame() { if (Screen.now == Screen.Playing && Score.bounces >= 20) Screen.next = Screen.Over; }

void Frame()
{
    switch (Screen.now) {
        case Screen.Menu: Begin(); break;
        case Screen.Playing: Steer(); break;
        case Screen.Over: Begin(); break;
    }
    PlaceBalls();
    text.Layout();
}

void Begin() { if (keyPressed(KeySpace)) Screen.next = Screen.Playing; }

void Steer()
{
    if (keyPressed(KeyP)) Pause.next = Pause.now == Pause.Paused ? Pause.Running : Pause.Paused;
    if (keyPressed(KeyS)) GameClock.speed = GameClock.speed < 1 ? 1 : 0.2;
}

[Enter(Screen.Menu)] void ShowMenu() { SayMenu(); }
void SayMenu() { cmd.Spawn(Words, text.makeText("Space starts", 64, text.TextCentre), DrawRect(float4(460, 480, 1000, 90)), During(Screen.Menu)); }

[Enter(Screen.Playing)] void StartGame() { ClearScore(); SpawnBalls(); SayKeys(); }
void ClearScore() { Score.bounces = 0; GameClock.speed = 1; }
[Threads(8)] void SpawnBalls(uint i) { cmd.Spawn(BallShape, Ball(float2(420 + 150 * float(i), 300 + 40 * float(i % 3)), float2(260 - 70 * float(i), 0))); }
void SayKeys() { cmd.Spawn(Words, text.makeText("P pauses    S slows time", 30, text.TextCentre), DrawRect(float4(460, 980, 1000, 60)), During(Screen.Playing)); }

[Enter(Pause.Paused)] void StopTime() { GameClock.paused = true; cmd.Spawn(Words, text.makeText("Paused", 90, text.TextCentre), DrawRect(float4(460, 100, 1000, 120)), During(Pause.Paused)); }
[Leave(Pause.Paused)] void GoOn() { GameClock.paused = false; }

[Enter(Screen.Over)] void ShowOver() { cmd.Spawn(Words, text.makeText("Over. Space plays again", 64, text.TextCentre), DrawRect(float4(460, 480, 1000, 90)), During(Screen.Over)); }

void PlaceBalls(in Ball b, ref DrawRect r) { r.rect = float4(b.at - Radius, 2 * Radius, 2 * Radius); }

colour WallLook(Wall, Pixel px)
{
    float2 p = px.uv * float2(1920, 1080);
    bool inside = p.x > Room.x && p.y > Room.y && p.x < Room.z && p.y < Room.w;
    return float4(inside ? float3(0.10, 0.12, 0.17) : float3(0.055, 0.06, 0.085), 1);
}

colour BallLook(in Ball b, Pixel px)
{
    float d = length(px.uv - 0.5) * 2;
    return float4(lerp(float3(1, 0.62, 0.3), float3(1, 0.86, 0.6), saturate(1 - px.uv.y)), saturate((1 - d) * Radius));
}

colour SpinnerLook(in Turning t, Pixel px)
{
    float2 p = px.uv - 0.5;
    float d = length(p) * 2, a = frac(atan2(p.y, p.x) / 6.2831853 - time * t.rate * 0.25);
    return float4(0.55, 0.75, 1, saturate((1 - d) * 50) * saturate((d - 0.7) * 50) * a);
}
