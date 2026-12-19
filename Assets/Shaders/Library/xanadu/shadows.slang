// xanadu.shadows: where a light's shadows and occlusion come from, each an IShadows (xanadu.light)
// handed to the lighting: Unshadowed, a lamp's shadow map (ShadowMap, LampShadow), occlusion read
// off the screen (ScreenOcclusion), a mask, and two at once (both(a, b)). A recorded scene's soft
// SDF shadows are scene.shadows(...).
module shadows;
import xanadu.stage;
import xanadu.math;
import xanadu.colour;
import xanadu.colours;
import xanadu.space;
import xanadu.mesh;
import xanadu.march;
import xanadu.light;

/// No shadows and no occlusion: every light reaches everything.
public struct Unshadowed : IShadows
{
    public float shadow(uint light, float3 p, float3 toLight, float far, float hardness) => 1.0;
    public float open(float3 p, float3 normal, float reach) => 1.0;
};

/// Two casters at once (made by both(a, b)): a scene's soft SDF shadows and a lamp's shadow map
/// of the meshes, so every maker shadows every other. Light is what both let through; open is the less open.
public struct BothShadows<A : IShadows, B : IShadows> : IShadows
{
    public A a;
    public B b;

    public __init(A a, B b) { this.a = a; this.b = b; }

    public float shadow(uint light, float3 p, float3 toLight, float far, float hardness)
    {
        float lit = a.shadow(light, p, toLight, far, hardness);
        return lit > 0.0 ? lit * b.shadow(light, p, toLight, far, hardness) : 0.0;
    }

    public float open(float3 p, float3 normal, float reach) => min(a.open(p, normal, reach), b.open(p, normal, reach));
};

/// `a` and `b` casting together (BothShadows): `both(scene.shadows(...), ShadowMap(...))`.
public BothShadows<A, B> both<A : IShadows, B : IShadows>(A a, B b) => BothShadows<A, B>(a, b);

/// One light's shadow map: how deep the nearest drawn thing is as `camera` (at the light,
/// looking at the origin) sees it, in an image the item's box's size, drawn by any maker's draw
/// through that camera. Darkens only light `light`; no occlusion of its own.
///
///     [Clear(1e30)] Image<float> lampDepth;
///     [MeshDraw(shade: fromLamp, counts: pool, copies: PAGES)]
///     MeshPart seenByLamp(MeshPart m) => pool.pulled(m, placed(), lampEye(m.corner.rest.size));
///     float fromLamp(ItemInput i) => i.depth;
///     // graph(): seenByLamp(lampDepth);   lighting: ShadowMap(Lighting.LAMP, lampDepth, lampEye(canvas.size), canvas.size)
public struct ShadowMap : IShadows
{
    public uint light;
    public Image<float> depth;
    public Camera camera;
    public float2 size;

    public __init(uint light, Image<float> depth, Camera camera, float2 size)
    {
        this.light = light;
        this.depth = depth;
        this.camera = camera;
        this.size = size;
    }

    public float shadow(uint requested, float3 p, float3 toLight, float far, float hardness)
    {
        if (requested != light)
            return 1.0;
        float3 v = camera.viewed(p);
        if (v.z < 1.0)
            return 1.0;
        float2 at = size * 0.5 + v.xy * camera.focal / v.z;
        float deep = v.z - camera.distance;
        // Two of the map's texels at this distance, so a surface never shadows itself.
        float bias = 2.0 + 2.0 * v.z / max(camera.focal, 1.0);
        // Nine taps a texel apart: a soft edge rather than the map's stairs.
        float lit = 0.0;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                float2 q = at + float2(x, y);
                if (any(q < 0.0) || any(q >= size))
                    lit += 1.0;
                else
                    lit += depth[uint2(q)] < deep - bias ? 0.0 : 1.0;
            }
        return lit / 9.0;
    }

    public float open(float3 p, float3 normal, float reach) => 1.0;
};

/// A lamp's shadows all round: the six faces of a cube round it (+x, -x, +y, -y, +z, -z), tiled
/// 3 x 2 over one box-sized image, each a 90° view from the lamp. A mesh draw fills it with
/// LampShadow.pulled over six times its pages (a sixth a face), its shade LampShadow.depthOf; the
/// lighting asks it for light `light` only.
///
///     [Clear(1e30)] Image<float> lampDepth;
///     uint2 lampParts() => LampShadow.counts(PAGES, pool);
///     [MeshDraw(shade: fromLamp, counts: lampParts, copies: PAGES * 6)]
///     MeshPart seenByLamp(MeshPart m) => LampShadow.pulled(m, placed(), LAMP, PAGES, pool);
///     float fromLamp(ItemInput i) => LampShadow.depthOf(i, PAGES);
///     // lighting: LampShadow(Lighting.LAMP, lampDepth, LAMP, canvas.size)
public struct LampShadow : IShadows
{
    public uint light;
    public Image<float> depth;
    public float3 lamp;
    public float2 size;

    public __init(uint light, Image<float> depth, float3 lamp, float2 size)
    {
        this.light = light;
        this.depth = depth;
        this.lamp = lamp;
        this.size = size;
    }

    /// Face `face`'s way ahead, right and down, as a matrix whose rows they are.
    public static float3x3 basis(uint face)
    {
        float3 ahead = face < 2 ? float3(face == 0 ? 1.0 : -1.0, 0.0, 0.0)
                     : face < 4 ? float3(0.0, face == 2 ? 1.0 : -1.0, 0.0)
                     : float3(0.0, 0.0, face == 4 ? 1.0 : -1.0);
        float3 reference = face == 2 || face == 3 ? float3(0.0, 0.0, 1.0) : float3(0.0, 1.0, 0.0);
        float3 right = normalize(cross(reference, ahead));
        return float3x3(right, cross(ahead, right), ahead);
    }

    /// The face a direction from the lamp looks through: its longest axis.
    public static uint faceOf(float3 d)
    {
        float3 a = abs(d);
        if (a.x >= a.y && a.x >= a.z)
            return d.x >= 0.0 ? 0u : 1u;
        if (a.y >= a.z)
            return d.y >= 0.0 ? 2u : 3u;
        return d.z >= 0.0 ? 4u : 5u;
    }

    /// Face `face`'s tile of a box `box` big: its top-left corner (x, y) and size (z, w), in the box's pixels.
    public static float4 tile(uint face, float2 box)
    {
        float2 t = box / float2(3.0, 2.0);
        return float4(float2(face % 3, face / 3) * t, t);
    }

    /// Where world point `p` lands in face `face`'s tile, and how far ahead of the lamp it is (z).
    public static float3 onFace(uint face, float3 lamp, float3 p, float2 box)
    {
        float3 v = mul(basis(face), p - lamp);
        float4 t = tile(face, box);
        float half = min(t.z, t.w) * 0.5;
        return float3(t.xy + t.zw * 0.5 + v.xy / max(v.z, 1e-3) * half, v.z);
    }

    /// The page a lamp draw's workgroup draws: `copy % pages` (its counts for the draw's `counts:`).
    public static uint2 counts(uint pages, Meshes pool) => pool.counts(int(copy % pages));

    /// A pool mesh draw's corner as face `copy / pages` sees it from `lamp`, for the lamp's map: the
    /// page is `copy % pages`. A triangle with a corner behind the face is dropped (the face it
    /// faces draws it).
    public static MeshPart pulled(MeshPart m, Placement3 placed, float3 lamp, uint pages, Meshes pool)
    {
        uint face = copy / pages;
        uint page = copy % pages;
        float3x3 b = basis(face);
        MeshVertex c;
        m = pool.part(m, c, int(page));
        bool behind = false;
        for (uint k = 0; k < 3 && !behind; k++)
            behind = mul(b, placed.toWorld(pool.corners[page * mesh.PAGE + m.triangle[k]].position) - lamp).z < 1.0;
        if (behind)
            m.triangle = uint3(0);
        float3 at = onFace(face, lamp, placed.toWorld(c.position), m.corner.rest.size);
        m.corner.position = m.corner.rest.position - m.corner.rest.size * 0.5 + at.xy;
        m.corner.depth = at.z;
        return m;
    }

    /// What LampShadow.pulled's shade writes: how far ahead of the lamp the pixel is, only inside
    /// its face's tile (outside it, nothing).
    public static float depthOf(ItemInput i, uint pages)
    {
        float4 t = tile(copy / pages, i.rest.size);
        float2 at = float2(group.pixel) + 0.5;
        if (any(at < t.xy) || any(at >= t.xy + t.zw))
            discard;
        return i.depth;
    }

    public float shadow(uint requested, float3 p, float3 toLight, float far, float hardness)
    {
        if (requested != light)
            return 1.0;
        uint face = faceOf(p - lamp);
        float3 at = onFace(face, lamp, p, size);
        float4 t = tile(face, size);
        float half = min(t.z, t.w) * 0.5;
        // Two of the map's texels at this distance, so a surface never shadows itself.
        float bias = 2.0 + 2.0 * at.z / max(half, 1.0);
        float lit = 0.0;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                float2 q = clamp(at.xy + float2(x, y), t.xy, t.xy + t.zw - 1.0);
                lit += depth[uint2(q)] < at.z - bias ? 0.0 : 1.0;
            }
        return lit / 9.0;
    }

    public float open(float3 p, float3 normal, float reach) => 1.0;
};

/// Ambient occlusion from what is drawn: around a point, how much of its half of the space is
/// already filled, read back from the shared depth (Visibility). Catches every maker, meshes
/// included; no shadows of its own. Seen through `camera`, at this pixel pass's pixel.
public struct ScreenOcclusion : IShadows
{
    public Image<float> depth;
    public Camera camera;
    /// The pixel asked about in the full-size depth, its place on the box, and the box's size.
    public float2 pixel;
    public float2 centred;
    public float2 size;

    /// At this pixel pass's own pixel.
    public __init(Image<float> depth, Camera camera, Canvas canvas) => this = ScreenOcclusion(depth, camera, float2(group.pixel), canvas.centred, canvas.size);

    /// At full-size `pixel` (`centred` on the box), from a pass over a smaller image (ShadowMask.of).
    public __init(Image<float> depth, Camera camera, float2 pixel, float2 centred, float2 size)
    {
        this.depth = depth;
        this.camera = camera;
        this.pixel = pixel;
        this.centred = centred;
        this.size = size;
    }

    public float shadow(uint light, float3 p, float3 toLight, float far, float hardness) => 1.0;

    /// Twelve points in the half ball over p, `reach` px across, each closed when the depth drawn
    /// where it lands is nearer than it (but not so much nearer that it is something far in front).
    public float open(float3 p, float3 normal, float reach)
    {
        float2 here = centred;
        float closed = 0.0;
        float spin = random(pixel) * TAU;
        for (uint k = 0; k < 12; k++)
        {
            float a = spin + k * 2.39996;
            float r = (k + 0.5) / 12.0;
            float3 d = float3(cos(a) * sqrt(r), sin(a) * sqrt(r), sqrt(1.0 - r));
            float3 side = normalize(cross(normal, abs(normal.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0)));
            float3 q = p + (side * d.x + cross(normal, side) * d.y + normal * d.z) * reach * (0.3 + 0.7 * r);
            float2 texel = pixel + camera.projected(q) - here;
            if (any(texel < 0.0) || any(texel >= size))
                continue;
            float drawn = depth[uint2(texel)];
            float wanted = camera.screenDepth(q);
            if (drawn < wanted - 2.0 && wanted - drawn < reach * 2.0)
                closed += 1.0;
        }
        return saturate(1.0 - closed / 12.0 * 1.2);
    }
};

/// Shadows and occlusion worked out at a part of the resolution (they are soft: a quarter of the
/// pixels shows the same), into one rgba16f image: x the sun, y lamp 0, z lamp 1 (Lighting.LAMP,
/// LAMP + 1; further lamps go unshadowed), w how open. A pass over the small image fills each
/// texel (ShadowMask.of, at the full-size pixel Visibility.under gives it); the full-size light
/// pass reads it back (the constructor), each of the four nearest texels weighted by how near it
/// is and by how like this pixel's its depth is, so an edge doesn't bleed across.
///
///     [Scale(0.5)] Image<float4> shadowed;
///     [Pixels(over: shadowed)]
///     void shadowing(ItemInput i, Canvas canvas)
///     {
///         Seen s = seen().at(Visibility.under(group.pixel, 2), camera, Visibility.underCentred(canvas.centred, 2));
///         shadowed[group.pixel] = ShadowMask.of(light, s, surfaceOf(s), caster);
///     }
///     // light pass: light.deferred(s, here, camera, ShadowMask(shadowed, depth, group.pixel, 2, s.depth))
public struct ShadowMask : IShadows
{
    /// The four values at this pixel, read back.
    public float4 here;

    /// What a texel holds for the surface `seen` shows: each shadowed light and the openness, as lit() asks them.
    public static float4 of<S : IShadows>(Lighting light, Seen seen, Surface surface, S caster)
    {
        if (!seen.found)
            return float4(1.0);
        float3 p = seen.position, n = surface.normal;
        float3 from = p + n * max(1.5, length(p - seen.ray.origin) * 1e-3);
        float4 v = float4(1.0);
        if (light.shadows > 0.0 && any(light.sunlight.rgb > 0.0))
            v.x = caster.shadow(Lighting.SUN, from, light.sun, light.far, light.shadows);
        for (uint l = 0; l < min(light.lamps, 2u); l++)
        {
            float3 to = light.lampAt[l].xyz - p;
            float gap = length(to);
            float lit = light.shadows > 0.0 ? caster.shadow(Lighting.LAMP + l, from, to / max(gap, 1e-3), gap, light.shadows) : 1.0;
            if (l == 0)
                v.y = lit;
            else
                v.z = lit;
        }
        if (light.occlusion > 0.0)
            v.w = caster.open(p, n, Lighting.OCCLUSION_REACH);
        return v;
    }

    /// The values at full-size `pixel`, `deep` into the screen, from `mask`, `every` pixels a texel.
    public __init(Image<float4> mask, Image<float> depth, uint2 pixel, uint every, float deep)
    {
        uint2 dims;
        mask.GetDimensions(dims.x, dims.y);
        uint2 full;
        depth.GetDimensions(full.x, full.y);
        float2 f = (float2(pixel) + 0.5) / float(every) - 0.5;
        int2 base = int2(floor(f));
        float2 w = f - float2(base);
        float tolerance = 6.0 + abs(deep) * 0.02;
        float4 sum = float4(0.0);
        float total = 0.0;
        for (int k = 0; k < 4; k++)
        {
            int2 at = clamp(base + int2(k & 1, k >> 1), int2(0), int2(dims) - 1);
            float near = ((k & 1) != 0 ? w.x : 1.0 - w.x) * ((k >> 1) != 0 ? w.y : 1.0 - w.y);
            float there = depth[min(uint2(at) * every, full - 1)];
            float like = max(1.0 - saturate(abs(there - deep) / tolerance), 1e-3);
            sum += mask[uint2(at)] * near * like;
            total += near * like;
        }
        here = sum / max(total, 1e-6);
    }

    public float shadow(uint light, float3 p, float3 toLight, float far, float hardness)
    {
        return light == Lighting.SUN ? here.x : light == Lighting.LAMP ? here.y : light == Lighting.LAMP + 1 ? here.z : 1.0;
    }

    public float open(float3 p, float3 normal, float reach) => here.w;
};
