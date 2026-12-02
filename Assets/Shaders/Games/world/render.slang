// The G-buffer every surface draws into once (albedo, normal, world point), lit afterwards a tile at a time by the
// lamps near it (lights.slang) and by the sun or moon and the sky in `compose` (frame.slang).

/// 0 = lit, 1 = albedo, 2 = normals, 3 = light alone, 4 = lamps per tile, 5 = AO, 6 = sun shadow.
[Default(0)] uniform int gbuffer;

struct GBuffer
{
    float4 albedo;          // rgb, a = shininess (over Water it is water)
    float4 normal;          // xyz, w = how much it glows
    float4 world;           // xyz, w = 1 where something was drawn, 2 where it is under a roof
};

static const float Water = 900;

Image<float4> gAlbedo;
Image<float4> gNormal;
[Precise] Image<float4> gWorld;
[DepthStencil] Image<float> gDepth;
