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
using render.fog as fog;
using render.shafts as shafts;
using render.exposure as exposure;
using render.edges as edges;
using render.tonemap as tonemap;

// The lit scene. The shapes are drawn into sceneShapes, which keeps each pixel's entity, the point of its surface and
// its depth. One rect then lights every pixel from that into sceneLight (linear, unbounded), working out the exact point
// and normal of the shape there. Sun shafts and a small picture of the scene's brightness are drawn from the two, and
// the last rect puts it all on the screen: exposed as the eye has adapted, tonemapped and anti-aliased.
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
/// The sun's shafts, a quarter of the screen.
pool Surface sceneShafts[1] { format: rgba16f, size: (480, 270), life: one_frame, after: sceneShapes };
/// How bright the scene is, small, kept for the next frame's eye.
pool Surface sceneBright[1] { format: rgba16f, size: (64, 36), life: multi_frame, after: sceneLight };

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

Target shaftsTarget()
{
    Target t = {};
    t.target = sceneShafts.claim();
    return t;
}

Target brightTarget()
{
    Target t = {};
    t.target = sceneBright.claim();
    return t;
}

prefab FullScreen { FillsTarget; DrawOrder(0); }
singleton LightPass : FullScreen { lightTarget(); }
singleton ShaftsPass : FullScreen { shaftsTarget(); }
singleton BrightPass : FullScreen { brightTarget(); }
singleton CompositePass : FullScreen { }

/// After this, this frame's shapes and lights are ready to be drawn lit.
public void LightScene()
{
    AdaptEyes();
    mesh.CutShapes();
    shapes.ListShapes();
    lights.BinLights();
    sky.FillSky();
    probes.UpdateProbes();
}

void AdaptEyes()
{
    exposure.Eyesight.scale = exposure.adapted(exposure.Eyesight.scale, sceneBright.claim());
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

/// The light of the point `seen` holds as it reaches the eye, along `ray` (the ray through the pixel, one unit ahead),
/// and in alpha which way it faces.
float4 lit(float4 seen, view.View v, float3 ray, float2 screenUv)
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
    // At a solid's silhouette the normal can turn a hair past the eye: bend it back, or litPoint would take it for the
    // back of a sheet and turn it into the solid.
    if (has<mesh.SphereSurface>(e.id) || has<mesh.CapsuleSurface>(e.id) || has<mesh.BoxSurface>(e.id) || has<mesh.TorusSurface>(e.id)) {
        float3 toEye = normalize(v.position - position);
        float under = 0.02 - dot(normal, toEye);
        if (under > 0) normal = normalize(normal + toEye * under);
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
    return float4(fog.fogged(light, v.position, s.position), edges.facing(s.normal));
}

[Blend(Replace)]
colour LightLook(LightPass, Pixel px)
{
    view.View v;
    if (!view.mainView(v)) return float4(0, 0, 0, 1);
    float3 ray = view.viewRay(v, px.screenUv);
    float4 seen = sampleSurface(sceneShapes.claim(), px.screenUv);
    if (seen.x > 0) return lit(seen, v, ray, px.screenUv);
    float3 along = normalize(ray);
    return float4(fog.fogged(sky.skyAlong(along), v.position, v.position + along * fog.FogSkyReach), 0);
}

[Blend(Replace)]
colour ShaftsLook(ShaftsPass, Pixel px)
{
    view.View v;
    if (!view.mainView(v)) return float4(0, 0, 0, 1);
    return float4(shafts.sunShafts(v, sceneShapes.claim(), px.screenUv), 1);
}

[Blend(Replace)]
colour BrightLook(BrightPass, Pixel px)
{
    return float4(exposure.brightness(sceneLight.claim(), px.screenUv), 0, 1);
}

[Blend(Replace)]
colour CompositeLook(CompositePass, Pixel px)
{
    float scale = exposure.exposureScale();
    float3 shown = edges.smoothed(sceneLight.claim(), sceneShapes.claim(), px.screenUv, scale);
    // the shafts are soft: added on the screen, so the edges under them stay smoothed
    float3 shafts = tonemap.tonemapped(sampleSurface(sceneShafts.claim(), px.screenUv).rgb * scale);
    return float4(shown + shafts * (1 - shown), 1);
}
