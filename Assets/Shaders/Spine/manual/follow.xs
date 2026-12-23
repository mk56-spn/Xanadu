module manual.follow;

// Following something: part of the way there each frame.

component Follower { float speed; }

void Follow(ref DrawRect r, in Follower f)
{
    float2 to = Leader.position - 0.5 * r.rect.zw;
    float part = saturate(f.speed * dt);
    r.rect.xy = lerp(r.rect.xy, to, part);
}

void Frame()
{
    MoveLeader();
    Follow();
    PlaceLeader();
}

void Start()
{
    cmd.Spawn(Dot, Follower(1.5));
    cmd.Spawn(Dot, Follower(3));
    cmd.Spawn(Dot, Follower(6));
    cmd.Spawn(Player);
}

// The rest sets the example up.

singleton Leader { float2 position; }
prefab Dot { DrawRect(float4(0, 0, 26, 26)); DrawOrder(1); }
prefab Player { DrawRect(float4(0, 0, 18, 18)); DrawOrder(2); }

void MoveLeader() { Leader.position = 0.5 * screenSize + float2(130 * sin(time * 0.9), 70 * sin(time * 1.8)); }
void PlaceLeader(ref DrawRect r, Player) { r.rect.xy = Leader.position - 9; }
colour DotLook(in Follower f, Dot, Pixel px) { return float4(0.45, 0.88, 0.92, (0.25 + 0.12 * f.speed) * saturate(13 - length(px.local))); }
colour PlayerLook(Player, Pixel px) { return float4(1, 1, 1, saturate(9 - length(px.local))); }
