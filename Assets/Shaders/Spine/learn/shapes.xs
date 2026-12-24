module learn.shapes;
using engine.mesh as mesh;
using engine.view as view;
using engine.place as place;

// 3D shapes and geometry of a game's own: engine.mesh's shapes, a flag made one grid point at a time, and stars whose corners
// come from a DynamicMesh. One light, no shadows.

component Paint { float3 colour = float3(1, 1, 1); }
component Spin { float3 perSecond; }
tag Flag;
tag Star;

prefab Camera { view.View; }
prefab Ball : mesh.SphereShape { Paint; DrawOrder(1); }
prefab Block : mesh.BoxShape { Paint; place.Rotation; Spin(float3(0.4, 0.6, 0)); DrawOrder(1); }
prefab Ring : mesh.TorusShape { Paint; place.Rotation; Spin(float3(0.7, 0.2, 0)); DrawOrder(1); }
prefab Banner { Flag; Paint; place.Position; DrawOrder(1); }
prefab Sky { FillsTarget; DrawOrder(0); }
prefab Stars { Star; DynamicMesh; DrawOrder(0); }

struct StarRow { float2 position; float size; };

singleton Background : Sky { }
singleton StarField : Stars { }

const uint StarCount = 200;

void Start()
{
    cmd.Spawn(Camera);
    cmd.Spawn(Ball, mesh.Radius(0.8), place.Position(float3(-2.4, 0, 6)), Paint(float3(0.9, 0.3, 0.25)));
    cmd.Spawn(Block, mesh.BoxSize(float3(1.2, 1.2, 1.2)), place.Position(float3(0, 0, 6)), Paint(float3(0.3, 0.6, 0.9)));
    cmd.Spawn(Ring, mesh.Radius(0.7), mesh.Thickness(0.25), place.Position(float3(2.4, 0, 6)), Paint(float3(0.95, 0.75, 0.2)));
    cmd.Spawn(Banner, place.Position(float3(0, 1.9, 6)), place.Scale(1.6), Paint(float3(0.4, 0.85, 0.5)));
}

void Frame()
{
    TurnShapes();
    MoveCamera();
    PlaceStars();
    mesh.CutShapes();
}

void TurnShapes(ref place.Rotation r, in Spin s) { r.rotation = normalize(place.turnThen(r.rotation, place.turned(s.perSecond * dt).rotation)); }
void MoveCamera(ref view.View v, Camera) { v = view.viewLooking(float3(0, -0.6, 0), 0, 0.12, 1); }

/// The mesh's rows, made again each frame in the frame's own memory.
void PlaceStars(ref DynamicMesh stars, Star)
{
    FrameSlice<StarRow> rows = frameArena.alloc<StarRow>(StarCount);
    for (uint i = 0; i < StarCount; i++) {
        StarRow row;
        row.position = frac(float2(i * 0.754877, i * 0.569840)) * screenSize;
        row.size = 1.5 + 2 * frac(i * 0.381);
        rows[i] = row;
    }
    stars = DynamicMesh(rows);
}

colour SkyLook(Background, Pixel px) { return float4(lerp(float3(0.02, 0.03, 0.08), float3(0.1, 0.08, 0.2), px.uv.y), 1); }

[Corners(6)]
void PlaceStar(Corner c, StarRow s, Star)
{
    static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
    float2 uv = corners[c.index], size = float2(s.size, s.size) * 2;
    c.place(s.position + (uv - 0.5) * size, uv, (uv - 0.5) * size, size);
}

[Blend(Add)] colour StarLook(DynamicMesh, Star, Pixel px) { return float4(1, 1, 1, 1) * saturate(1 - length(px.uv - 0.5) * 2); }

[Grid(24, 16)]
float3 PlaceBanner(GridPoint p, Flag) { return float3((p.uv - 0.5) * float2(2, 0.8), 0.12 * p.uv.x * sin(p.uv.x * 8 - time * 4)); }

float3 lit(float3 colour, float3 normal)
{
    const float3 light = normalize(float3(-0.4, -0.8, -0.5));
    return colour * (0.25 + 0.75 * saturate(dot(normal, light)));
}

[Opaque] colour ShapeLook(Entity e, in Paint p, mesh.Shape, Pixel px) { return float4(lit(p.colour, mesh.shapePoint(e, px.uv).normal), 1); }

[Opaque] colour BannerLook(in Paint p, Flag, Pixel px)
{
    float3 n = normalize(px.normal);
    return float4(lit(p.colour, n.z > 0 ? -n : n), 1);
}
