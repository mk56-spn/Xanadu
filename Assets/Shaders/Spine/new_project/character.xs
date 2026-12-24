module new_project.character;
using engine.anim as anim;
using engine.camera as camera;
using engine.place as place;

// The winged character of Xanadu-Legacy (December 2024), drawn from the polygons and the idle animation of its scene
// (Rendering/CharVisuals.tscn at 55aff02). One look, one rectangle: positions are the scene's pixels round her middle.

/// The side of the square she is drawn in, in world pixels.
public const float CharacterBox = 300;

/// Which way she faces (1 right, -1 left), how far her wings are up and how far her hair and skirt lean, 0 to 1.
public component Pose { float facing = 1; float wings; float sway; }

public prefab Character { place.Position; camera.InWorld(float2(CharacterBox, CharacterBox)); DrawRect; Pose; anim.Player; DrawOrder(3); }

/// The scene's idle animation: two seconds there and two back, the wings done with their half after one.
public motion Idle loop {
    Pose.wings { 0: 0; 1: 1; 3: 1; 4: 0; }
    Pose.sway { 0: 0; 2: 1; 4: 0; }
}

const float3 Red = float3(0.996, 0.208, 0.329);
const float3 Dark = float3(0.209, 0.209, 0.209);

const uint BackWing = 0, BackWingCorners = 11;
const uint FrontWing = 11, FrontWingCorners = 10;
const uint Eye = 21, EyeCorners = 4;
const uint Head = 25, HeadCorners = 5;
const uint Fringe = 30, FringeCorners = 5;
const uint Torso = 35, TorsoCorners = 6;
const uint Belt = 41, BeltCorners = 4;
const uint Skirt = 45, SkirtCorners = 5;
const uint Hair = 50, HairCorners = 15;

float2 cornerAt(uint i)
{
    static const float2 corners[65] = {
        float2(-63.63, -26.215), float2(-76.7808, -32.1359), float2(-160, -32), float2(-181.371, -19.6054), float2(-166.958, -16.9557), float2(-140, -12), float2(-128, -16), float2(-104, -12), float2(-100, -4), float2(-80, 0), float2(-64, -16),   // BackWing
        float2(-63.63, -26.215), float2(-76.7808, -32.1359), float2(-160, -32), float2(-181.371, -19.6054), float2(-140, -12), float2(-128, -16), float2(-104, -12), float2(-100, -4), float2(-80, 0), float2(-64, -16),   // FrontWing
        float2(8, -46), float2(13, -41.25), float2(13, -46.25), float2(8, -51),   // Eye
        float2(10, -56), float2(8, -46), float2(14, -41), float2(6, -36), float2(-2, -40),   // Head
        float2(8, -46), float2(12.1807, -42.5161), float2(14, -41), float2(14, -46), float2(11, -53.75),   // Fringe
        float2(-15, -6), float2(-4, -4), float2(4, -24), float2(-4, -41), float2(-9, -43), float2(-17, -18),   // Torso
        float2(-3.85797, -3.30748), float2(-19, 0), float2(-13, -7), float2(-4, -4),   // Belt
        float2(-4, -3), float2(8, 64), float2(-40, 64), float2(-24, 52), float2(-13.295, -1.11515),   // Skirt
        float2(-3, -58), float2(-9, -47), float2(-16, -40), float2(-24, -12), float2(-24, 20), float2(-32, 32), float2(-20, 36), float2(-12, 32), float2(0, 20), float2(-4, -12), float2(4, -24), float2(4, -40), float2(14, -56), float2(10, -60), float2(2, -60)   // Hair
    };
    return corners[i];
}

/// How much of a pixel at p a polygon covers. `sharpness` is target pixels per unit of p.
float polygonCover(float2 p, uint first, uint count, float sharpness)
{
    float nearest = 1e9, side = 1;
    for (uint i = 0, j = count - 1; i < count; j = i, i++) {
        float2 a = cornerAt(first + i), b = cornerAt(first + j), edge = b - a, w = p - a;
        float2 off = w - edge * saturate(dot(w, edge) / dot(edge, edge));
        nearest = min(nearest, dot(off, off));
        bool above = p.y >= a.y, below = p.y < b.y, left = edge.x * w.y > edge.y * w.x;
        if ((above && below && left) || (!above && !below && !left)) side = -side;
    }
    return saturate(0.5 - side * sqrt(nearest) * sharpness);
}

float lineCover(float2 p, float2 a, float2 b, float width, float sharpness)
{
    float2 edge = b - a;
    return saturate(0.5 - (length(p - a - edge * saturate(dot(p - a, edge) / dot(edge, edge))) - width * 0.5) * sharpness);
}

/// Lays a colour over what is there; `under` is premultiplied.
float4 over(float4 under, float3 paint, float cover) { return under * (1 - cover) + float4(paint * cover, cover); }

/// p in the space of a part that is placed at `at` and turned by `angle`.
float2 inPart(float2 p, float2 at, float angle)
{
    float c = cos(angle), s = sin(angle);
    p -= at;
    return float2(c * p.x + s * p.y, c * p.y - s * p.x);
}

/// A wing: its polygon, the white line along its lower edge, and a ring with a dot.
float4 drawWing(float4 under, float2 p, uint first, uint count, float shade, float sharpness)
{
    p /= 0.715;
    sharpness *= 0.715;
    under = over(under, Red * shade, polygonCover(p, first, count, sharpness));
    float ring = length(p - float2(-121.3, 5));
    under = over(under, Red * shade, max(saturate(0.5 - (ring - 3.7) * sharpness), saturate(0.5 - (abs(ring - 12.5) - 1.8) * sharpness)));
    static const float2 trim[6] = { float2(-80.4, -0.3), float2(-100.4, -4.3), float2(-103.4, -11.3), float2(-128.4, -16.3), float2(-140.4, -12.3), float2(-181.4, -19.3) };
    float cover = 0;
    for (uint i = 0; i < 5; i++) cover = max(cover, lineCover(p, trim[i], trim[i + 1], 2, sharpness));
    return over(under, float3(1, 1, 1) * shade, cover);
}

colour CharacterLook(Character, in Pose pose, in DrawRect r, Pixel px)
{
    float sharpness = r.rect.z / CharacterBox;
    float2 p = (px.uv - 0.5) * CharacterBox;
    p.x *= pose.facing;

    float4 c = float4(0, 0, 0, 0);
    c = drawWing(c, inPart(p, float2(22.39, -25.68), lerp(0.0524, 0.1222, pose.wings)), BackWing, BackWingCorners, 0.39, sharpness);
    c = drawWing(c, inPart(p, float2(16.39, -24.68), lerp(-0.0524, 0.0873, pose.wings)), FrontWing, FrontWingCorners, 1, sharpness);

    float2 head = (p - float2(4, -11)) / float2(1, 0.8);
    c = over(c, float3(0, 0.4, 1), polygonCover(head, Eye, EyeCorners, sharpness));
    c = over(c, Dark, polygonCover(head + float2(0, 0.25), Head, HeadCorners, sharpness));
    c = over(c, Dark, polygonCover(head + float2(0, 3.75), Fringe, FringeCorners, sharpness));

    float2 body = p - float2(10, 0);
    c = over(c, float3(0.84, 0.176, 0.276), polygonCover(body, Torso, TorsoCorners, sharpness));
    c = over(c, float3(1, 1, 1), polygonCover(body, Belt, BeltCorners, sharpness));
    c = over(c, float3(0.05, 0.05, 0.05), polygonCover(inPart(body, float2(0, 0), lerp(0.1431, 0, pose.sway)), Skirt, SkirtCorners, sharpness));

    // Her hair leans: the further down, the further sideways.
    float2 hair = p - float2(9, -58);
    hair.x -= hair.y * 0.0873 * pose.sway;
    c = over(c, Red, polygonCover(hair - float2(-8.81, 58.12), Hair, HairCorners, sharpness));

    return float4(c.rgb / max(c.a, 0.0001), c.a);
}
