module manual.move;

// Moving at the same speed at any frame rate.

component Velocity { float2 perSecond; }

void Move(ref DrawRect r, in Velocity v)
{
    r.rect.xy += v.perSecond * dt;
}

void ComeBack(ref DrawRect r, Velocity)
{
    if (r.rect.x > screenSize.x) r.rect.x = -r.rect.z;
    if (r.rect.y > screenSize.y) r.rect.y = -r.rect.w;
}

void Frame()
{
    Move();
    ComeBack();
}

prefab Puck
{
    Velocity(float2(140, 90));
    DrawRect(float4(60, 60, 36, 36));
    DrawOrder(1);
}

// The rest sets the example up.

void Start() { cmd.Spawn(Puck); }
colour PuckLook(Puck, Pixel px) { return float4(0.45, 0.88, 0.92, saturate(18 - length(px.local))); }
