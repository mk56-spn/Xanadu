module manual.systems;

// Six blocks that fall, each at its own speed.

component Speed { float value; }

void Fall(ref DrawRect r, in Speed s)
{
    r.rect.y += 60 * s.value * dt;
}

void Frame()
{
    Fall();
    BackToTop();
}

// The rest sets the example up.

prefab Block { Speed; DrawRect; DrawOrder(1); }

void Start()
{
    for (uint i = 0; i < 6; i++)
        cmd.Spawn(Block, Speed(0.6 + 0.45 * float((i * 5) % 6)), DrawRect(float4(22 + 64 * i, 40 * i, 28, 28)));
}

void BackToTop(ref DrawRect r, Block) { if (r.rect.y > screenSize.y) r.rect.y = -30; }

colour BlockLook(in Speed s, Block, Pixel px)
{
    float3 tint = lerp(float3(0.45, 0.88, 0.92), float3(1, 0.62, 0.42), saturate((s.value - 0.6) / 2.2));
    return float4(tint, 1);
}
