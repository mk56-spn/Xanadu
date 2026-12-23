module manual.beat;

// Something that jumps on every beat.

singleton Beat { float perMinute = 120; float since; }

void CountBeats()
{
    float beats = time * Beat.perMinute / 60;
    Beat.since = frac(beats);
}

void Hop(ref DrawRect r, Dancer)
{
    float up = 1 - Beat.since;
    r.rect.y = 150 - 70 * up * up;
}

void Frame()
{
    CountBeats();
    Hop();
}

// The rest sets the example up.

prefab Dancer { DrawRect(float4(172, 150, 56, 56)); DrawOrder(1); }
void Start() { cmd.Spawn(Dancer); }
colour DancerLook(Dancer, Pixel px) { return float4(lerp(float3(0.45, 0.88, 0.92), float3(1, 1, 1), pow(1 - Beat.since, 4)), saturate(28 - length(px.local))); }
