module naive.squares;

// What the obvious code costs: a loop makes 100,000 red squares, each an entity, and every one moves every frame.

const uint Squares = 100000;
const float Size = 8;

component Velocity { float2 perSecond; }
prefab Square { Velocity; DrawRect; DrawOrder; }

void Start()
{
    for (uint i = 0; i < Squares; i++) {
        float2 at = frac(float2(i * 0.754877, i * 0.569840)) * (screenSize - Size);
        float turn = i * 2.4, speed = 60 + 240 * frac(i * 0.381966);
        cmd.Spawn(Square, DrawRect(rect: float4(at, Size, Size)), Velocity(float2(cos(turn), sin(turn)) * speed));
    }
}

void Frame() { Move(); }

/// Moves a square, and turns it back at the edges.
void Move(ref DrawRect r, ref Velocity v)
{
    float2 at = r.rect.xy + v.perSecond * dt, most = screenSize - Size;
    if (at.x < 0 || at.x > most.x) v.perSecond.x = -v.perSecond.x;
    if (at.y < 0 || at.y > most.y) v.perSecond.y = -v.perSecond.y;
    r.rect.xy = clamp(at, 0, most);
}

[Opaque] colour SquareLook(Square, Pixel px) { return float4(1, 0, 0, 1); }
