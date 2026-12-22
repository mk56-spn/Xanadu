module naive.links;

// 66,000 dots move freely, and 33,000 links each hold on to two of them. A link is an entity with two handles and no code
// that updates it: as it is drawn it reads where its dots are now.

const uint Links = 33000;
const float Size = 2, Thickness = 1.5;

component Velocity { float2 perSecond; }
component Link { Entity a; Entity b; }
component Hue { float3 colour; }
prefab Dot { Velocity; Hue; DrawRect; DrawOrder(1); }
prefab Line { Link; Hue; DrawOrder(0); }

float2 heading(float n) { return float2(cos(n * 2.4), sin(n * 2.4)) * (12 + 50 * frac(n * 0.381966)); }

void Start()
{
    for (uint i = 0; i < Links; i++) {
        float2 at = frac(float2(i * 0.754877, i * 0.569840)) * (screenSize - Size);
        float3 colour = 0.55 + 0.45 * cos(6.2832 * (at.x / screenSize.x * 0.6 + float3(0.55, 0.75, 0.0)));
        Entity a = cmd.Spawn(Dot, DrawRect(rect: float4(at, Size, Size)), Velocity(heading(i)), Hue(colour));
        Entity b = cmd.Spawn(Dot, DrawRect(rect: float4(at, Size, Size)), Velocity(heading(i + 0.5)), Hue(colour));
        cmd.Spawn(Line, Link(a, b), Hue(colour));
    }
}

void Frame() { Move(); }

/// Moves a dot, and turns it back at the edges.
void Move(ref DrawRect r, ref Velocity v)
{
    float2 at = r.rect.xy + v.perSecond * dt, most = screenSize - Size;
    if (at.x < 0 || at.x > most.x) v.perSecond.x = -v.perSecond.x;
    if (at.y < 0 || at.y > most.y) v.perSecond.y = -v.perSecond.y;
    r.rect.xy = clamp(at, 0, most);
}

/// Where a dot is this moment.
float2 centre(Entity dot) { return get<DrawRect>(dot).rect.xy + Size * 0.5; }

/// A thin quad from one dot to the other. The further apart they are the fainter it is: worked out here, once a line, and
/// handed to its pixels as uv.x.
[Meshlet(4, 2)]
void PlaceLine(Meshlet m, in Link l)
{
    m.setCounts(4, 2);
    if (m.thread < 4) {
        float2 a = centre(l.a), b = centre(l.b), uv = float2(m.thread & 1, m.thread >> 1);
        float2 along = b - a;
        float2 side = float2(-along.y, along.x) / max(length(along), 0.001) * Thickness * (uv.y - 0.5);
        float2 at = (lerp(a, b, uv.x) + side) / screenSize;
        m.setCorner(m.thread, float4(at.x * 2 - 1, 1 - at.y * 2, 0, 1), float2(0.7 / (1 + length(along) * 0.02), uv.y));
    }
    if (m.thread == 0) {
        m.setTriangle(0, 0, 1, 3);
        m.setTriangle(1, 0, 3, 2);
    }
}

[Blend(Add)] colour LineLook(Link, in Hue h, Pixel px) { return float4(h.colour * px.uv.x, 1); }
[Opaque] colour DotLook(Dot, in Hue h, Pixel px) { return float4(h.colour, 1); }
