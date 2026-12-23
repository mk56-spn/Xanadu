module manual.prefabs;

// A prefab built on another one.

component Turn { float speed = 1; }

prefab Card
{
    DrawRect(float4(0, 0, 70, 100));
    DrawOrder(1);
}

prefab Joker : Card { Turn(4); }

void Start()
{
    cmd.Spawn(Card, DrawRect(float4(60, 90, 70, 100)));
    cmd.Spawn(Card, DrawRect(float4(165, 90, 70, 100)));
    cmd.Spawn(Joker, DrawRect(float4(270, 90, 70, 100)));
}

void Frame() { Sway(); }

void Sway(ref DrawRect r, in Turn t)
{
    r.rect.y = 90 + 20 * sin(time * t.speed);
}

colour CardLook(Card, Pixel px)
{
    return float4(0.93, 0.92, 0.88, 1);
}

// The rest sets the example up.

colour JokerMark(Joker, Pixel px) { return float4(0.8, 0.25, 0.2, saturate(18 - length(px.local))); }
