module manual.input;
using engine.input;

// The arrow keys and the mouse.

void Steer(ref DrawRect r, Player)
{
    if (keyHeld(KeyLeft)) r.rect.x -= 240 * dt;
    if (keyHeld(KeyRight)) r.rect.x += 240 * dt;
    if (Pointer.held != 0)
        r.rect.xy = Pointer.position - 20;
}

void Frame()
{
    Steer();
}

// The rest sets the example up.

prefab Player { DrawRect(float4(180, 110, 40, 40)); DrawOrder(1); }
void Start() { cmd.Spawn(Player); }
colour PlayerLook(Player, Pixel px) { return float4(Pointer.held != 0 ? float3(1, 1, 1) : float3(1, 0.72, 0.42), saturate(20 - length(px.local))); }
