module manual.components;

// Three entities of the same prefab, told apart by what their components hold.

component Size { float width = 40; }
component Paint { float3 colour = float3(1, 1, 1); }
tag Glowing;

prefab Dot { Size; Paint; DrawRect; DrawOrder(1); }

void Start()
{
    cmd.Spawn(Dot, Paint(float3(1, 0.72, 0.42)));
    cmd.Spawn(Dot, Size(90), Glowing);
    cmd.Spawn(Dot, Paint(float3(0.45, 0.88, 0.92)));
}

// The rest sets the example up.

void Frame() { Place(); }

void Place(Entity e, ref DrawRect r, in Size s)
{
    float2 middle = float2(80 + 120 * float((e.id + 1) % 3), 0.5 * screenSize.y);
    r.rect = float4(middle - 0.5 * s.width, s.width, s.width);
}

colour DotLook(in Paint p, in Size s, !Glowing, Pixel px) { return float4(p.colour, saturate(0.5 * s.width - length(px.local))); }

colour GlowingLook(in Paint p, in Size s, Glowing, Pixel px)
{
    float d = length(px.local) / (0.5 * s.width);
    return float4(p.colour, saturate(1 - d) * (0.7 + 0.3 * sin(time * 4)));
}
