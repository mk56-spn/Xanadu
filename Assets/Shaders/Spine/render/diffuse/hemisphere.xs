module render.diffuse.hemisphere;
use render.lit;
use render.sky.sky;

// Light from all round as a hemisphere, CryEngine 2's outdoor ambient: the sky's light from above and the ground's
// from below, blended by how far the normal turns up. The sky's is read off the sky slot (straight up and at the
// horizon), the ground's is the sun and sky on a ground of albedo 0.3. Knows nothing of what stands near (AO does).

float3 diffuseHemisphere(float3 n)
{
    float3 toSun = skySunToward();
    float3 flat = normalize(float3(n.x, 0.0, n.z) + float3(1e-4, 0.0, 0.0));
    float3 above = (sky(LitUp) + sky(normalize(flat + LitUp * 0.3))) * 0.5 * 3.1415927;
    float3 below = 0.3 * (skySun() * saturate(dot(toSun, LitUp)) + above);
    return lerp(below, above, dot(n, LitUp) * 0.5 + 0.5);
}
