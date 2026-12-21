module render.exposure;

// The eye adapting. Each frame the lit scene is boiled down to a small picture of its brightness (log2 of luminance);
// next frame its average is taken and the exposure moves towards the one that puts that average at the key.

/// Where the average brightness should land, how fast the eye follows (per second), and how much brighter (+) or darker
/// (-) than that the picture is, in stops.
[Default(0.25)] uniform float adaptKey;
[Default(1.5)] uniform float adaptRate;
[Default(0)] uniform float exposureStops;

public static const uint BrightAcross = 64;
public static const uint BrightDown = 36;

/// The exposure the eye has come to, a scale on the light; 0 until it has seen the scene.
public singleton Eyesight { float scale; }

/// One pixel of the small picture at `uv`, from the lit scene `light`: (log2 luminance, 1).
public float2 brightness(Entity light, float2 uv)
{
    float sum = 0;
    for (uint i = 0; i < 4; i++) {
        float2 aside = (float2(i & 1, i >> 1) - 0.5) / float2(BrightAcross * 2, BrightDown * 2);
        float3 c = sampleSurface(light, uv + aside).rgb;
        sum += log2(max(dot(c, float3(0.2126, 0.7152, 0.0722)), 1e-4));
    }
    return float2(sum / 4, 1);
}

/// The exposure moved on a frame towards what the small picture `bright` asks for.
public float adapted(float was, Entity bright)
{
    float sum = 0, seen = 0;
    for (uint y = 0; y < 9; y++)
        for (uint x = 0; x < 16; x++) {
            float2 b = sampleSurface(bright, (float2(x, y) + 0.5) / float2(16, 9)).rg;
            sum += b.x * b.y;
            seen += b.y;
        }
    if (seen < 1) return was;
    float target = clamp(adaptKey / exp2(sum / seen), 0.05, 20.0);
    return was <= 0 ? target : exp2(lerp(log2(was), log2(target), 1 - exp(-dt * adaptRate)));
}

/// What the light is scaled by before the tonemap.
public float exposureScale()
{
    return (Eyesight.scale > 0 ? Eyesight.scale : 1) * exp2(exposureStops);
}
