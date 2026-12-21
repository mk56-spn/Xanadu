module render.scene;
using engine.mesh as mesh;
using engine.view as view;
using render.shapes as shapes;
using render.shading as shading;
using render.lights as lights;
using render.sky as sky;
using render.shadows as shadows;
using render.ao as ao;
using render.probes as probes;
using render.reflections as reflections;

// The lit scene. The shapes are drawn into sceneShapes, which keeps each pixel's entity, the point of its surface and
// its depth. One rect then lights every pixel from that into sceneLight (linear, unbounded), working out the exact point
// and normal of the shape there, and the last rect puts it on the screen.
//
//     prefab Crate : mesh.BoxShape { shapes.Material; scene.sceneTarget(); }
//     void Frame() { MoveCamera(); …; scene.LightScene(); }
//
// A shape of a game's own (a [Grid] function) is lit when the function and the entity have LitMesh, and it casts no
// shadow: the rays see engine.mesh's shapes only.

/// What a game's own geometry has to be lit: its function and its entities name it.
public tag LitMesh;

/// Each pixel: the entity + 1 (0: nothing drawn), where on it (a shape's uv, a LitMesh's normal) and how far ahead.
pool Surface sceneShapes[1] { format: rgba32f, size: screen, depthStencil: true, life: one_frame };
/// The lit scene, linear and unbounded.
pool Surface sceneLight[1] { format: rgba16f, size: screen, life: one_frame, after: sceneShapes };

/// Where an entity is drawn for this library to light it.
public Target sceneTarget()
{
    Target t = {};
    t.target = sceneShapes.claim();
    return t;
}

Target lightTarget()
{
    Target t = {};
    t.target = sceneLight.claim();
    return t;
}

prefab FullScreen { FillsTarget; DrawOrder(0); }
singleton LightPass : FullScreen { lightTarget(); }
singleton CompositePass : FullScreen { }

/// How much brighter (+) or darker (-) the picture is, in stops.
[Default(-1)] uniform float exposureStops;

/// After this, this frame's shapes and lights are ready to be drawn lit.
public void LightScene()
{
    mesh.CutShapes();
    shapes.ListShapes();
    lights.BinLights();
    sky.FillSky();
    probes.UpdateProbes();
}

float2 octahedral(float3 n)
{
    n /= abs(n.x) + abs(n.y) + abs(n.z);
    return n.z >= 0 ? n.xy : (1 - abs(n.yx)) * select(n.xy >= 0, 1.0, -1.0);
}

float3 fromOctahedral(float2 p)
{
    float3 n = float3(p, 1 - abs(p.x) - abs(p.y));
    if (n.z < 0) n.xy = (1 - abs(n.yx)) * select(n.xy >= 0, 1.0, -1.0);
    return normalize(n);
}

[Opaque]
colour SeenShapeLook(Entity e, shapes.Material, mesh.Shape, Pixel px)
{
    view.View v;
    view.drawnView(v);
    return float4(e.id + 1, px.uv, dot(v.row3, float4(px.worldPos, 1)));
}

[Opaque]
colour SeenMeshLook(Entity e, shapes.Material, LitMesh, Pixel px)
{
    view.View v;
    view.drawnView(v);
    return float4(e.id + 1, octahedral(normalize(px.normal)), dot(v.row3, float4(px.worldPos, 1)));
}

/// The colour of the point `seen` holds, along `ray` (the ray through the pixel, one unit ahead).
float3 lit(float4 seen, view.View v, float3 ray, float2 screenUv)
{
    Entity e = { uint(seen.x) - 1, 0 };
    float3 position, normal;
    if (has<mesh.Shape>(e.id)) {
        mesh.ShapePoint p = mesh.shapePoint(e, seen.yz);
        position = p.position;
        normal = p.normal;
    } else {
        position = v.position + ray * seen.w;
        normal = fromOctahedral(seen.yz);
    }
    shading.LitPoint s = shading.litPoint(position, normal, v.position, get<shapes.Material>(e.id));
    float3 toSun = sky.sunToward();
    float3 light = float3(0, 0, 0);
    if (dot(s.normal, toSun) > 0)
        light = shading.shadeLight(s, toSun, sky.sunLight()) * shadows.lightSeen(s.position, s.normal, toSun, shapes.RayFar, sky.sunSize);
    light += lights.pointLightsOn(s, screenUv, seen.w);
    float shown = ao.skyShown(s.position, s.normal, e.id);
    float3 irradiance = probes.irradianceAt(v.position, s.position, s.normal);
    light += shading.shadeAround(s, irradiance * shown, reflections.reflectedLight(s, v.position) * shown);
    return light;
}

[Blend(Replace)]
colour LightLook(LightPass, Pixel px)
{
    view.View v;
    if (!view.mainView(v)) return float4(0, 0, 0, 1);
    float3 ray = view.viewRay(v, px.screenUv);
    float4 seen = sampleSurface(sceneShapes.claim(), px.screenUv);
    float3 light = seen.x > 0 ? lit(seen, v, ray, px.screenUv) : sky.skyAlong(normalize(ray));
    return float4(light, 1);
}

/// The ACES filmic curve (Narkowicz's fit), then sRGB.
float3 tonemapped(float3 light)
{
    float3 c = light * exp2(exposureStops);
    c = saturate((c * (2.51 * c + 0.03)) / (c * (2.43 * c + 0.59) + 0.14));
    return select(c <= 0.0031308, c * 12.92, 1.055 * pow(max(c, 0.0), 1.0 / 2.4) - 0.055);
}

[Blend(Replace)]
colour CompositeLook(CompositePass, Pixel px)
{
    return float4(tonemapped(sampleSurface(sceneLight.claim(), px.screenUv).rgb), 1);
}
