module render.reflections.cubemap;
use engine.view;
use engine.mesh;
use render.lit;
use render.surfaces;
use render.sky.sky;
use render.diffuse.hemisphere;

// Reflections from a cubemap, as CryEngine 2 lit its shiny things: the world drawn round a point into six faces, and a
// pixel reads the face its mirror way points into. Here the cube is drawn round the eye every frame (CryEngine 2 baked
// most of its cubes where a designer put them, and none of them moved): six views, a View with the Target of its
// envCube face each, and every lit shape drawn into all six by env_look, lit simply (the sun without shadows, the
// hemisphere round it). Where the cube holds nothing, the sky. A rough surface sees the hemisphere instead, by
// roughness. Not corrected for parallax, as theirs weren't: near things reflect from the eye's place, not the pixel's.

public const float EnvPixels = 256.0;

/// A view drawing a face of the cube round the eye.
public tag EnvFace;

system env_start
    once
{
    list uint state[1];
    if (state[0] != 0u) return;
    for (uint i = 0u; i < 6u; i++) {
        let face = spawn;
        add EnvFace to face;
        add View() to face;
        add Target(envCube.slot(i)) to face;
    }
    state[0] = 1u;
}

/// Each face round the eye, every frame.
system env_fit
    after view_find
    each entity e (inout View v, in Target t) with EnvFace
{
    uint eye = view_find.found[0];
    if (eye == 0u) return;
    v = viewFace(get<View>(eye - 1u).eye.xyz, t.target.id - envCube.claim().id, EnvPixels);
}

/// Every lit shape into each face: the sun on it and the hemisphere round it.
[Opaque]
system env_look
    each fragment px of entity e (in Finish f, in Transform t) into envCube
{
    MeshPoint p = meshPointAt(e.id, px);
    uint view = viewDrawing(view_find.found, view_find.drawing);
    float3 from = view != 0u ? get<View>(view - 1u).eye.xyz : p.at;
    float3 n = dot(p.normal, from - p.at) < 0.0 ? -p.normal : p.normal;
    float3 toSun = skySunToward();
    float3 light = f.albedo.rgb / 3.1415927 * (skySun() * saturate(dot(n, toSun)) + diffuseHemisphere(n));
    merge float4(light, 1.0) into e.target;
}

/// What the cube shows along `d`.
float3 envAlong(float3 d)
{
    float3 a = abs(d);
    uint face = a.x >= a.y && a.x >= a.z ? (d.x > 0.0 ? 0u : 1u) : (a.y >= a.z ? (d.y > 0.0 ? 2u : 3u) : (d.z > 0.0 ? 4u : 5u));
    View v = viewFace(float3(0.0, 0.0, 0.0), face, EnvPixels);
    float4 c = viewClip(v, d);
    float2 uv = float2(c.x / c.w * 0.5 + 0.5, 0.5 - c.y / c.w * 0.5);
    float4 seen = sampleSurface(envCube.slot(face), uv);
    return seen.a > 0.0 ? seen.rgb : sky(d);
}

float3 reflectCubemap(Lit s)
{
    float3 d = reflect(-s.toEye, s.normal);
    float3 blur = diffuseHemisphere(d) / 3.1415927;
    return lerp(envAlong(d), blur, saturate(s.roughness * s.roughness * 2.0));
}
