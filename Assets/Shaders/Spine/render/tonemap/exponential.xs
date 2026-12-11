module render.tonemap.exponential;

// CryEngine 2's tonemap: 1 - exp(-light), which keeps the darks linear and rolls every highlight smoothly into white.

float3 tonemapExponential(float3 c) { return 1.0 - exp(-max(c, 0.0)); }
