module manual.events;

// A ball that says when it lands, and a floor that answers.

event Landed { Entity ball; float speed; }

void Bounce(Entity e, ref DrawRect r, ref Fall f)
{
    f.speed += 900 * dt;
    r.rect.y += f.speed * dt;
    if (r.rect.y < 180) return;
    r.rect.y = 180;
    cmd.Emit(Landed(e, f.speed));
    f.speed = -480;
}

void Flash(Landed l) { Floor.flash = 1; }

void Frame()
{
    Bounce();
    Flash();
    Fade();
}

// The rest sets the example up.

component Fall { float speed; }
singleton Floor { float flash; }
prefab Ball { Fall; DrawRect(float4(180, 40, 40, 40)); DrawOrder(2); }
prefab Ground { DrawRect(float4(0, 220, 400, 6)); DrawOrder(1); }
void Start() { cmd.Spawn(Ball); cmd.Spawn(Ground); }
void Fade() { Floor.flash = max(Floor.flash - 3 * dt, 0); }
colour BallLook(Ball, Pixel px) { return float4(1, 0.72, 0.42, saturate(20 - length(px.local))); }
colour GroundLook(Ground, Pixel px) { return float4(lerp(float3(0.35, 0.4, 0.55), float3(1, 0.95, 0.8), Floor.flash), 1); }
