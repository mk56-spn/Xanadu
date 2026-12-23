module manual.first;
using engine.text as text;

// The first program: one entity, moved every frame and drawn.

prefab Ball
{
    DrawRect(float4(0, 0, 60, 60));
    DrawOrder(1);
}

void Start()
{
    cmd.Spawn(Ball);
}

void Frame()
{
    Swing();
}

void Swing(ref DrawRect r, Ball)
{
    r.rect.x = 170 + 120 * sin(time * 3);
    r.rect.y = 130;
}

colour BallLook(Ball, Pixel px)
{
    float edge = 30 - length(px.local);
    return float4(1, 0.72, 0.42, saturate(edge));
}
