module manual.looks;

// A look works out the colour of a pixel.

prefab Moon
{
    DrawRect(float4(90, 20, 220, 220));
    DrawOrder(1);
}

void Start() { cmd.Spawn(Moon); }

colour MoonLook(Moon, Pixel px)
{
    float d = length(px.local) - 66;
    float shade = saturate(0.6 - 0.008 * px.local.x);
    float glow = exp(-max(d, 0) / 12);
    float3 dark = float3(1, 0.62, 0.42);
    float3 c = lerp(dark, float3(1, 0.95, 0.8), shade);
    return float4(c, d < 0 ? 1 : 0.6 * glow);
}

// The rest sets the example up.

void Frame() { Drift(); }
void Drift(ref DrawRect r, Moon) { r.rect.y = 14 + 6 * sin(time); }
