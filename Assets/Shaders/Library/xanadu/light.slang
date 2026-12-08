// xanadu.light: the shared scene. Every maker (a mesh draw, a march, anything) writes only
// how deep the nearest thing is and whose it is: Visibility, a depth image and an id image
// (makers.sdf, makers.mesh). One pass then reads both back at each pixel (Seen), rebuilds the
// surface there from its maker (scene.surface for a recorded scene, Seen.onMesh for a pool
// triangle) and lights it once, whoever made it, so a mesh drawn into a marched room gets the
// room's lamp, shadows and occlusion.
//
//     [Clear(1e30)] Image<float> depth;    // pixels into the screen; empty is Visibility.EMPTY
//     Image<uint> ids;      // whose: makers.NONE where nothing is
//     Image<float4> shown;
//
//     Visibility seen() => Visibility(depth, ids);
//
//     [MeshDraw(shade: ringSeen, counts: pool, copies: PAGES)]    // a pool draw writes depth and ids
//     MeshPart ringDrawn(MeshPart m) => pool.pulled(m, placed(), eye(m.corner.rest.size));
//     IdTexels ringSeen(ItemInput i) => Visibility.texels(i.depth, makers.mesh(copy, drawnTriangle));
//
//     [Pixels]
//     void illuminate(ItemInput i, Canvas canvas)
//     {
//         Camera camera = eye(canvas.size);
//         Seen s = seen().at(group.pixel, camera, canvas);
//         Surface here = Surface(s.onMesh(placed(), pool).normal, colours.orange);
//         shown[group.pixel] = Lighting().deferred(s, here, camera, Unshadowed());
//     }
//
//     void graph()
//     {
//         ringDrawn(depth, ids);                         // an image for each field of IdTexels
//         illuminate();
//         present(shown, depth);
//     }
//
// Shadows and occlusion come from an IShadows (the casters are xanadu.shadows'): Unshadowed for none, scene.shadows(...) for a
// recorded scene's soft SDF shadows, cast on everything seen.
module light;
import xanadu.stage;
import xanadu.math;
import xanadu.colour;
import xanadu.colours;
import xanadu.space;
import xanadu.mesh;
import xanadu.march;

// ---- Materials --------------------------------------------------------------------------

/// What a surface is made of: its colour, how tight its highlight is (0 none), how much light
/// of its own it gives (0 none, 1 its colour at full whatever the light, more for HDR).
public struct Material
{
    public colour base;
    public float shine;
    public float glow;

    public __init(colour base, float shine = 30.0, float glow = 0.0) { this.base = base; this.shine = shine; this.glow = glow; }

    /// A copy giving `amount` light of its own.
    public Material glowing(float amount) { Material m = this; m.glow = amount; return m; }

    /// Between this one and `other`, `t` of the way.
    public Material mixed(Material other, float t) => Material(lerp(base, other.base, t), lerp(shine, other.shine, t), lerp(glow, other.glow, t));
};

// ---- The light ---------------------------------------------------------------------------

/// The light a scene is shot in: a sun, up to four lamps, the sky's light from above and the
/// ground's from below, and what shows where nothing is. A closed room keeps the sun out.
public struct Lighting
{
    /// Towards the sun (normalised).
    public float3 sun;
    /// The sun's colour; black turns it off.
    public colour sunlight;
    /// Each lamp's place (xyz) and how far it reaches before it is down to half (w).
    public float4 lampAt[4];
    public colour lampLight[4];
    public uint lamps;
    public colour sky;
    public colour ground;
    /// What a ray that meets nothing shows: transparent lets what is behind the item show.
    public colour background;
    /// How sharp shadows are: higher is harder; 0 turns them off.
    public float shadows;
    /// How dark creases and corners get (ambient occlusion), 0 for none.
    public float occlusion;
    /// Fog from `fog.x` to `fog.y` away from the camera, fading to the background; 0, 0 for none.
    public float2 fog;
    /// How far rays and shadows look.
    public float far;

    public __init()
    {
        sun = normalize(float3(-0.5, -0.8, -0.6));
        sunlight = colour(1.0, 0.95, 0.85);
        for (uint k = 0; k < 4; k++)
        {
            lampAt[k] = float4(0.0);
            lampLight[k] = colours.black;
        }
        lamps = 0;
        sky = colour(0.4, 0.5, 0.65);
        ground = colour(0.2, 0.16, 0.12);
        background = colours.transparent;
        shadows = 16.0;
        occlusion = 1.0;
        fog = float2(0.0);
        far = 8000.0;
    }

    /// Default studio lighting over `background`.
    public __init(colour background)
    {
        this = Lighting();
        this.background = background;
    }

    /// How far out, in pixels, occlusion looks for what closes a point in: a caster listing
    /// objects for it lists everything within this of what it sees.
    public static const float OCCLUSION_REACH = 60.0;

    /// Which light IShadows.shadow is asked about: the sun, or lamp k as LAMP + k.
    public static const uint SUN = 0, LAMP = 1;

    /// A copy with the sun towards `direction`.
    public Lighting sunFrom(float3 direction) { Lighting l = this; l.sun = normalize(direction); return l; }

    /// A copy without the sun.
    public Lighting sunless() { Lighting l = this; l.sunlight = colours.black; return l; }

    /// A copy with one more lamp at `position`, in `light`, reaching `reach` (past four, ignored).
    public Lighting lamp(float3 position, colour light, float reach = 1000.0)
    {
        Lighting l = this;
        if (l.lamps < 4)
        {
            l.lampAt[l.lamps] = float4(position, reach);
            l.lampLight[l.lamps] = light;
            l.lamps++;
        }
        return l;
    }

    /// A copy fogged from `near` to `far` towards `into` (which becomes the background too).
    public Lighting fogged(float near, float far, colour into) { Lighting l = this; l.fog = float2(near, far); l.background = into; return l; }
};


// ---- What a pixel shows --------------------------------------------------------------------

/// What a pixel shows before it is lit, as its maker rebuilt it: which way it faces (world
/// space, out of it) and what it is made of.
public struct Surface
{
    public float3 normal;
    public Material material;

    /// Something facing `normal`, made of `m`.
    public __init(float3 normal, Material m)
    {
        this.normal = normalize(normal);
        material = m;
    }

    public __init(float3 normal, colour c) => this = Surface(normal, Material(c));

    /// A copy facing the eye, whichever side it was seen from: for open sheets lit on both sides.
    public Surface facing(float3 toEye) { Surface s = this; if (dot(s.normal, toEye) < 0.0) s.normal = -s.normal; return s; }
};

/// Whose a pixel is, as an id image holds it: the maker in the top two bits, then which of
/// its things (a recorded scene's object, a pool's triangle). 0 is nothing.
/// A pool page's size, out here: inside makers, `mesh` is makers.mesh.
static const uint POOL_PAGE = mesh.PAGE;

public namespace makers
{
    public static const uint NONE = 0, SDF = 1, MESH = 2, CLUSTER = 3;

    /// A recorded scene's object (scene.Object, counted from 0).
    public uint sdf(uint object) => (SDF << 30) | object;

    /// A mesh pool's triangle: its page (a pool draw's `copy`) and its number there (`drawnTriangle`).
    public uint mesh(uint page, uint triangle) => (MESH << 30) | (page * POOL_PAGE + triangle);

    /// A world entity's triangle (xanadu.vis): its cluster in the frame's Clusters and its number there.
    public uint cluster(uint index, uint triangle) => (CLUSTER << 30) | (index << 7) | triangle;

    /// Which maker an id is: NONE, SDF, MESH or CLUSTER.
    public uint kind(uint id) => id >> 30;

    /// Which of the maker's things it is.
    public uint index(uint id) => id & 0x3FFFFFFFu;
}

/// What a draw's shade returns to write Visibility's two images (Visibility.texels).
public struct IdTexels
{
    public float depth;
    public uint id;
};

/// One pixel of Visibility, read back: whether anything is there, how deep, whose, and where
/// in the world (on the ray through the pixel).
public struct Seen
{
    public bool found;
    public float depth;
    public uint id;
    public Ray ray;
    public float3 position;

    /// Its maker: makers.NONE, SDF or MESH.
    public property uint maker => makers.kind(id);
};

/// Where a pool triangle was seen: its normal (world space, out of its front) and uv there.
public struct MeshPoint
{
    public float3 normal;
    public float2 uv;
};

/// Where `ray` crosses the triangle a, b, c: the weights of b and c (a's is what's left), clamped onto it.
public float2 crossing(Ray ray, float3 a, float3 b, float3 c)
{
    // Möller-Trumbore: where the ray crosses the triangle's plane, in its two edges.
    float3 e1 = b - a, e2 = c - a;
    float3 q = cross(ray.direction, e2);
    float det = dot(e1, q);
    float3 from = ray.origin - a;
    float inv = abs(det) > 1e-12 ? 1.0 / det : 0.0;
    float u = saturate(dot(from, q) * inv);
    float v = saturate(dot(ray.direction, cross(from, e1)) * inv);
    return float2(u, v);
}

public extension Seen
{
    /// The pool triangle this pixel shows (a makers.mesh id), placed by `placed` as its draw
    /// placed it: the ray meets the triangle, and its corners' normals and uvs are blended there.
    public MeshPoint onMesh(Placement3 placed, Meshes pool)
    {
        uint n = makers.index(id);
        uint base = n - n % mesh.PAGE;
        uint packed = pool.triangles[n];
        MeshVertex a = pool.corners[base + (packed & 0xFFu)];
        MeshVertex b = pool.corners[base + ((packed >> 8) & 0xFFu)];
        MeshVertex c = pool.corners[base + ((packed >> 16) & 0xFFu)];
        float2 uv = crossing(ray, placed.toWorld(a.position), placed.toWorld(b.position), placed.toWorld(c.position));
        float u = uv.x, v = uv.y, w = max(1.0 - u - v, 0.0);
        MeshPoint m;
        m.normal = normalize(rotate3(a.normal * w + b.normal * u + c.normal * v, placed.angles));
        m.uv = a.uv * w + b.uv * u + c.uv * v;
        return m;
    }
}

/// The shared scene's images, the graph's own: `depth` (r32f, pixels into the screen, cleared
/// to EMPTY) and `ids` (r32ui, whose). A maker's draw writes both (texels); a pixel pass puts
/// and reads them at its pixel.
public struct Visibility
{
    /// What a cleared depth holds: nothing there. Declare the depth image cleared to it: `clear: 1e30`.
    public static const float EMPTY = 1e30;

    public Image<float> depth;
    public Image<uint> ids;

    public __init(Image<float> depth, Image<uint> ids)
    {
        this.depth = depth;
        this.ids = ids;
    }

    /// How deep the nearest thing at `pixel` is: EMPTY where nothing is.
    public float depthAt(uint2 pixel) => depth[pixel];

    /// `id` put at `pixel`, `depth` deep, over whatever was there: test depthAt first to keep the nearest.
    public void put(uint2 pixel, float depth, uint id)
    {
        this.depth[pixel] = depth;
        ids[pixel] = id;
    }

    /// What a draw's shade returns to write both images: `depth` (the draw's `i.depth`) and `id`.
    public static IdTexels texels(float depth, uint id)
    {
        IdTexels t;
        t.depth = depth;
        t.id = id;
        return t;
    }

    /// The pixel read back, seen through `camera` (a pixel pass's own pixel and canvas).
    public Seen at(uint2 pixel, Camera camera, Canvas canvas) => at(pixel, camera, canvas.centred);

    /// The pixel read back, its place on the box (`centred`, from the box's middle) given: for a pass
    /// over a smaller image reading the full-size one (ShadowMask.of).
    public Seen at(uint2 pixel, Camera camera, float2 centred)
    {
        Seen s;
        s.depth = depth[pixel];
        s.id = ids[pixel];
        s.found = s.depth < EMPTY * 0.5 && s.id != makers.NONE;
        s.ray = camera.ray(centred);
        s.position = s.ray.at(camera.along(centred, s.found ? s.depth : 0.0));
        return s;
    }

    /// The pixel read back, seen through first-person `eye` (draws placed with `m.seen(…, eye)`), `centred` its place
    /// from the box's middle.
    public Seen at(uint2 pixel, Eye eye, float2 centred)
    {
        Seen s;
        s.depth = depth[pixel];
        s.id = ids[pixel];
        s.found = s.depth < EMPTY * 0.5 && s.id != makers.NONE;
        s.ray = eye.ray(centred);
        s.position = s.ray.at(eye.along(centred, s.found ? s.depth : 0.0));
        return s;
    }

    /// For a pass over an image `every` times smaller: the full-size pixel its texel reads (the
    /// texel's top-left one), and that pixel's place on the box from the texel's.
    public static uint2 under(uint2 texel, uint every) => texel * every;
    public static float2 underCentred(float2 centred, uint every) => centred + 0.5 - float(every) * 0.5;
};

// ---- Shadows ------------------------------------------------------------------------------

/// Where shadows and occlusion come from, for the lighting.
public interface IShadows
{
    /// How much of light `light` (Lighting.SUN, or Lighting.LAMP + k for lamp k), towards `toLight`,
    /// reaches p, 0..1, looking `far`; soft at `hardness`.
    public float shadow(uint light, float3 p, float3 toLight, float far, float hardness);

    /// How open p is, facing `normal`, 0..1: 1 in the open, less in creases. `reach` px out.
    public float open(float3 p, float3 normal, float reach);
};

// ---- Lighting a surface -------------------------------------------------------------------

public extension Lighting
{
    /// The light one source gives: diffuse and highlight, `amount` of it.
    float3 lightFrom(float3 n, float3 toLight, float3 toEye, Material m, float3 light, float amount)
    {
        float3 rgb = m.base.rgb * amount;
        if (m.shine > 0.0)
            rgb += lights.specular(n, toLight, toEye, m.shine) * amount * 0.4;
        return light * rgb;
    }

    /// `s`, at world `position`, lit: the sun and each lamp (shadowed), the sky from above and the
    /// ground from below (occluded by `caster`), its own glow, and fog; seen through `camera`.
    public colour lit<S : IShadows>(Surface s, float3 position, Camera camera, S caster)
    {
        Material m = s.material;
        float3 n = s.normal;
        float away = length(position - camera.eye);
        float3 toEye = (camera.eye - position) / max(away, 1e-3);
        float3 base = m.base.rgb;
        float3 from = position + n * max(1.5, away * 1e-3);
        float3 rgb = float3(0.0);
        if (any(sunlight.rgb > 0.0))
        {
            float sunny = lights.diffuse(n, sun);
            if (shadows > 0.0 && sunny > 0.0)
                sunny *= caster.shadow(SUN, from, sun, far, shadows);
            rgb += lightFrom(n, sun, toEye, m, sunlight.rgb, sunny);
        }
        for (uint l = 0; l < lamps; l++)
        {
            float3 to = lampAt[l].xyz - position;
            float gap = length(to);
            float3 toLamp = to / max(gap, 1e-3);
            float fall = gap / max(lampAt[l].w, 1.0);
            float lamp = lights.diffuse(n, toLamp) / (1.0 + fall * fall);
            if (shadows > 0.0 && lamp > 1e-3)
                lamp *= caster.shadow(LAMP + l, from, toLamp, gap, shadows);
            rgb += lightFrom(n, toLamp, toEye, m, lampLight[l].rgb, lamp);
        }
        float openness = occlusion > 0.0 ? lerp(1.0, caster.open(position, n, OCCLUSION_REACH), occlusion) : 1.0;
        float above = saturate(0.5 - 0.5 * n.y);   // up is -y
        rgb += base * (sky.rgb * above + ground.rgb * (1.0 - above)) * openness * 0.6;
        rgb += base * m.glow;
        colour c = colour(rgb, 1.0);
        if (fog.y > fog.x)
            c = lerp(c, background, camera.fog(position, fog.x, fog.y));
        return c;
    }

    /// What a pixel shows: `here`, the surface its maker rebuilt at `seen`, lit through `camera`;
    /// the background where nothing is. Every thread of the tile reaches it, so `caster` may be
    /// one that lists the tile (scene.shadows).
    public colour deferred<S : IShadows>(Seen seen, Surface here, Camera camera, S caster)
    {
        if (!seen.found)
            return background;
        return lit(here, seen.position, camera, caster);
    }
}
