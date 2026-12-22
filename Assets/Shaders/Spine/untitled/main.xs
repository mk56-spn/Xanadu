module untitled.main;


prefab Square { DrawRect; DrawOrder; }

void Start()
{
    for (int i = 0; i < 200000; i++)
    {
        cmd.Spawn(Square, DrawRect(rect: float4(100, 100, 500, 50)));   // x, y, width, height

    }
}

void Frame() {
    
}

[Opaque] colour SquareLook(Square, Pixel px) {
    return float4(1, 0, 0, 1);
    }