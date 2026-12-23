module manual.frame;

// The frame is a list of what happens, in order.

singleton Game { bool stopped; float angle; }

void Frame()
{
    ReadSpace();
    if (!Game.stopped) Turn();
    PlaceHand();
}

void Turn() { Game.angle += 1.5 * dt; }

// The rest sets the example up.

prefab Hand { DrawRect; DrawOrder(1); }
void Start() { for (uint i = 0; i < 12; i++) cmd.Spawn(Hand); }
void ReadSpace() { if (frac(time / 4) < dt / 4) Game.stopped = !Game.stopped; }

void PlaceHand(Entity e, ref DrawRect r, Hand)
{
    float a = Game.angle + 0.5236 * float(e.id % 12);
    r.rect = float4(0.5 * screenSize + 90 * float2(cos(a), sin(a)) - 12, 24, 24);
}

colour HandLook(Entity e, Hand, Pixel px)
{
    float strength = 0.25 + 0.75 * float(e.id % 12) / 11;
    float3 tint = Game.stopped ? float3(0.98, 0.52, 0.62) : float3(0.45, 0.88, 0.92);
    return float4(tint, strength * saturate(12 - length(px.local)));
}
