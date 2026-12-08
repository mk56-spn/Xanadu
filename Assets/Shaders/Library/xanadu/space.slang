// xanadu.space: what everything 3D shares, whether it is built into a mesh (xanadu.mesh), marched
// (xanadu.march) or recorded into a scene (xanadu.scene): turns, a placement, the camera, a point
// with the way it faces, and the usual lighting terms.
//
// Space is in pixels: x right, y down, z into the screen, and with the camera's default lens
// something at depth 0 shows 1:1.
module space;
import xanadu.math;
import xanadu.colour;

/// p turned by `angles` radians: round x (pitch, nodding), then y (yaw, turning), then z (roll).
public float3 rotate3(float3 p, float3 angles)
{
    float c = cos(angles.x), s = sin(angles.x);
    p = float3(p.x, c * p.y - s * p.z, s * p.y + c * p.z);
    c = cos(angles.y); s = sin(angles.y);
    p = float3(c * p.x + s * p.z, p.y, -s * p.x + c * p.z);
    c = cos(angles.z); s = sin(angles.z);
    return float3(c * p.x - s * p.y, s * p.x + c * p.y, p.z);
}

/// Where thing `k` of a grid `cells` across and down sits, `apart` px between neighbours, the grid
/// centred on the origin and filled a row at a time from the top left: laying out a tour or a shelf.
public float3 inGrid(uint k, uint2 cells, float2 apart)
{
    float2 at = float2(k % cells.x, k / cells.x) - (float2(cells) - 1.0) * 0.5;
    return float3(at * apart, 0.0);
}

/// rotate3's turn as a matrix: mul(rotation3(angles), p) is rotate3(p, angles). Worth it when one
/// turn is applied to many points (work it out once, not its sines per point).
public float3x3 rotation3(float3 angles)
{
    float3 c = cos(angles), s = sin(angles);
    float3x3 x = float3x3(1.0, 0.0, 0.0, 0.0, c.x, -s.x, 0.0, s.x, c.x);
    float3x3 y = float3x3(c.y, 0.0, s.y, 0.0, 1.0, 0.0, -s.y, 0.0, c.y);
    float3x3 z = float3x3(c.z, -s.z, 0.0, s.z, c.z, 0.0, 0.0, 0.0, 1.0);
    return mul(z, mul(y, x));
}

/// Where a 3D thing sits: moved by offset, turned by angles (radians round x, y, then z) and
/// sized by scale, each round its own centre.
public struct Placement3
{
    public float3 offset = float3(0.0);
    public float3 angles = float3(0.0);
    public float scale = 1.0;

    public __init() {}
    public __init(float3 offset, float3 angles = float3(0.0), float scale = 1.0)
    {
        this.offset = offset;
        this.angles = angles;
        this.scale = scale;
    }

    /// A point in the thing's own space, placed.
    public float3 toWorld(float3 p) => rotate3(p * scale, angles) + offset;

    /// A world point in the thing's own space: toWorld undone.
    public float3 toLocal(float3 p) => unrotate3(p - offset, angles) / scale;
}

/// p turned back by `angles`: rotate3 undone (z, then y, then x, each the other way).
public float3 unrotate3(float3 p, float3 angles)
{
    p = rotate3(p, float3(0.0, 0.0, -angles.z));
    p = rotate3(p, float3(0.0, -angles.y, 0.0));
    return rotate3(p, float3(-angles.x, 0.0, 0.0));
}

/// Anything placed in 3D: surfaces. moved, turned and scaled work on all of them.
public interface IPlaced3
{
    public property Placement3 placement3 { get; set; }
}

/// A perspective camera on `target` (the origin by default) from `distance` in front (it looks
/// along +z), `focal` the lens in pixels: the default (`focal` = `distance`) shows depth 0 at 1:1.
/// orbited swings it round `target`; lookingAt moves what it orbits and looks at.
public struct Camera
{
    public float distance;
    public float focal;
    /// How far it has swung round `target`: right (yaw), up (pitch), in radians.
    public float yaw = 0.0;
    public float pitch = 0.0;
    /// What it orbits and looks at: the origin by default.
    public float3 target = float3(0.0);

    public __init(float distance, float focal = 0.0)
    {
        this.distance = distance;
        this.focal = focal > 0.0 ? focal : distance;
    }

    /// A camera at `eye` looking at the origin, `focal` its lens: a lamp's view for its shadow map.
    public __init(float3 eye, float focal)
    {
        distance = max(length(eye), 1e-3);
        this.focal = focal;
        // eye = -distance (sin yaw cos pitch, sin pitch, cos yaw cos pitch), from the orbit's turns.
        pitch = asin(clamp(-eye.y / distance, -1.0, 1.0));
        yaw = atan2(-eye.x, -eye.z);
    }

    /// A copy swung round `target`, `yaw` to the right and `pitch` up, in radians.
    public Camera orbited(float yaw, float pitch)
    {
        Camera c = this;
        c.yaw += yaw;
        c.pitch += pitch;
        return c;
    }

    /// A copy orbiting and looking at `target` instead of the origin.
    public Camera lookingAt(float3 target)
    {
        Camera c = this;
        c.target = target;
        return c;
    }

    /// A world point in the camera's own space: x right, y down, z ahead of it.
    public float3 viewed(float3 p)
    {
        // Swinging the camera one way is turning the world the other.
        p = rotate3(p - target, float3(0.0, -yaw, 0.0));
        p = rotate3(p, float3(pitch, 0.0, 0.0));
        return p + float3(0.0, 0.0, distance);
    }

    /// Where a world point lands, in pixels from the quad's centre.
    public float2 projected(float3 p)
    {
        float3 v = viewed(p);
        return v.xy * focal / max(v.z, 1.0);
    }

    /// How far ahead of the camera a world point is.
    public float depth(float3 p) => viewed(p).z;

    /// How many pixels across a ball of `radius` round world point `centre` shows: what a level of
    /// detail is picked by. A ball reaching behind the camera counts from 1 pixel ahead.
    public float across(float3 centre, float radius) => 2.0 * radius * focal / max(depth(centre) - radius, 1.0);

    /// How far into the screen a world point is, in pixels: 0 on the orbit's centre (the item's
    /// plane), as ItemVertex.depth, present's depth and Surfaces measure it.
    public float screenDepth(float3 p) => depth(p) - distance;

    /// How much fog lies between the camera and `p`, 0 nearer than `near` to 1 at `far` and
    /// beyond: lerp a colour towards the sky by it so distance fades.
    public float fog(float3 p, float near, float far) => smoothstep(near, far, depth(p));

    /// Where the camera is, in world space.
    public property float3 eye
    {
        get
        {
            float3 e = float3(0.0, 0.0, -distance);
            e = rotate3(e, float3(-pitch, 0.0, 0.0));
            return target + rotate3(e, float3(0.0, yaw, 0.0));
        }
    }
}

/// A camera standing somewhere and looking about, as a player's eyes do: first person. Where Camera swings round the
/// origin, an eye turns on the spot. Mesh draws take it through `m.seen(world, normal, eye)`, which hands the GPU the
/// division by distance, so walls that run past the eye are cut at the near plane rather than folded over it.
public struct Eye
{
    public float3 position;
    /// Turned right, and down, in radians.
    public float yaw;
    public float pitch;
    /// The lens, in pixels: half the box's height over the tangent of half the field of view.
    public float focal;

    public __init(float3 position, float yaw, float pitch, float focal)
    {
        this.position = position;
        this.yaw = yaw;
        this.pitch = pitch;
        this.focal = focal;
    }

    /// The lens for a box `height` pixels tall showing `fov` radians from top to bottom.
    public static float lens(float height, float fov) => height * 0.5 / tan(fov * 0.5);

    /// A world point in the eye's own space: x right, y down, z ahead.
    public float3 viewed(float3 p) => rotate3(rotate3(p - position, float3(0.0, -yaw, 0.0)), float3(pitch, 0.0, 0.0));

    /// Where a world point lands, in pixels from the box's middle (squashed onto the eye when behind it).
    public float2 projected(float3 p)
    {
        float3 v = viewed(p);
        return v.xy * focal / max(v.z, 1.0);
    }

    /// The way through a point `fromMiddle` pixels from the box's middle, in the world: projected undone, a ray to march.
    public float3 way(float2 fromMiddle)
        => normalize(rotate3(rotate3(float3(fromMiddle / focal, 1.0), float3(-pitch, 0.0, 0.0)), float3(0.0, yaw, 0.0)));

    /// The way through pixel `pixel` of a box `size` big, in the world.
    public float3 way(float2 pixel, float2 size) => way(pixel + 0.5 - size * 0.5);

    /// Whether any corner of the oriented box (`origin` plus edges `rx`, `dy`, `oz`) may lie inside this eye's view of
    /// `screenSize`, widened by `margin`. Conservative: never drops a visible box.
    public bool seesBox(float3 origin, float3 rx, float3 dy, float3 oz, float2 screenSize, float margin = 1.15)
    {
        float slopeX = (screenSize.x * 0.5 / focal) * margin;
        float slopeY = (screenSize.y * 0.5 / focal) * margin;
        uint outMask = 0x1Fu;
        for (uint ci = 0; ci < 8 && outMask != 0; ci++)
        {
            float3 c = origin + ((ci & 1) != 0 ? rx : float3(0)) + ((ci & 2) != 0 ? dy : float3(0)) + ((ci & 4) != 0 ? oz : float3(0));
            float3 v = viewed(c);
            uint m = 0;
            if (v.z <= 1.0) m |= 1;
            if (v.x < -slopeX * v.z) m |= 2;
            if (v.x >  slopeX * v.z) m |= 4;
            if (v.y < -slopeY * v.z) m |= 8;
            if (v.y >  slopeY * v.z) m |= 16;
            outMask &= m;
        }
        return outMask == 0;
    }

    /// Which way it looks, and that flattened onto the ground with its right: what walking moves along.
    public property float3 ahead => rotate3(rotate3(float3(0.0, 0.0, 1.0), float3(-pitch, 0.0, 0.0)), float3(0.0, yaw, 0.0));
    public property float3 forward => float3(sin(yaw), 0.0, cos(yaw));
    public property float3 right => float3(cos(yaw), 0.0, -sin(yaw));

    /// The box on the screen, from the middle in pixels (min, max), a ball of `radius` round `centre` can light, or
    /// none (min past max) when it is wholly behind the eye: a light's quad.
    public float4 covers(float3 centre, float radius, float2 halfBox)
    {
        float3 v = viewed(centre);
        if (v.z < -radius)
            return float4(1.0, 1.0, -1.0, -1.0);
        if (v.z - radius < 8.0)
            return float4(-halfBox, halfBox);
        float2 middle = v.xy * focal / v.z;
        float reach = radius * focal / sqrt(max(v.z * v.z - radius * radius, 1.0));
        return clamp(float4(middle - reach, middle + reach), float4(-halfBox, -halfBox), float4(halfBox, halfBox));
    }
}

/// A point on a surface: where it is and which way it faces (towards the outside: the side whose
/// uv reads left to right, top to bottom when you look at it).
public struct SurfacePoint
{
    public float3 position;
    public float3 normal;
};

// ---- What every placed thing can do -------------------------------------------------

public extension<P : IPlaced3> P
{
    /// Moves it by `offset` in 3D.
    [mutating] public void move(float3 offset) { var p = placement3; p.offset += offset; placement3 = p; }

    /// Turns it by `angles` radians round x (nod), y (turn) and z (roll).
    [mutating] public void turn(float3 angles) { var p = placement3; p.angles += angles; placement3 = p; }

    /// Makes it `factor` times bigger round its centre.
    [mutating] public void scale(float factor) { var p = placement3; p.scale *= factor; placement3 = p; }

    /// A copy moved by `offset` in 3D.
    public P moved(float3 offset) { P r = this; r.move(offset); return r; }

    /// A copy turned by `angles` radians round x (nod), y (turn) and z (roll).
    public P turned(float3 angles) { P r = this; r.turn(angles); return r; }

    /// A copy `factor` times bigger.
    public P scaled(float factor) { P r = this; r.scale(factor); return r; }
}

// ---- Lighting terms ----------------------------------------------------------------------

/// The usual lighting terms, each 0..1 to scale a colour by. Directions point away from the
/// surface (towards the light, towards the eye) and are normalised.
public namespace lights
{
    /// `base` lit as a studio would at a point of any surface (its position and normal), seen
    /// from `eye`: a key light from the upper left, a fill, a sheen and a rim. Two-sided. What
    /// surface.lit() does, for a point you worked out yourself.
    public colour studio(SurfacePoint s, float3 eye, colour base, float shininess = 40.0)
    {
        float3 toEye = normalize(eye - s.position);
        float3 n = dot(s.normal, toEye) < 0.0 ? -s.normal : s.normal;
        float3 key = normalize(float3(-0.5, -0.8, -0.6));
        float light = 0.18 + 0.82 * diffuse(n, key) + 0.15 * diffuse(n, normalize(float3(0.6, 0.3, -0.5)));
        float3 rgb = base.rgb * light;
        rgb += specular(n, key, toEye, shininess) * 0.5;
        rgb += rim(n, toEye, 3.0) * 0.25 * base.rgb;
        return colour(rgb, base.a);
    }

    /// Lambert's diffuse light: how squarely the surface faces the light.
    public float diffuse(float3 normal, float3 toLight) => saturate(dot(normal, toLight));

    /// Diffuse light wrapped round the edge by `wrap` (0 plain, 1 all the way): soft, skin-like.
    public float wrapped(float3 normal, float3 toLight, float wrap = 0.5) => saturate((dot(normal, toLight) + wrap) / (1.0 + wrap));

    /// Blinn-Phong's highlight: tighter with a higher `shininess`.
    public float specular(float3 normal, float3 toLight, float3 toEye, float shininess = 40.0)
    {
        float3 h = normalize(toLight + toEye);
        return pow(saturate(dot(normal, h)), shininess) * (shininess + 8.0) / 32.0;
    }

    /// A rim light: bright where the surface turns away at its edge (Fresnel's look); `power` tightens it.
    public float rim(float3 normal, float3 toEye, float power = 3.0) => pow(1.0 - saturate(dot(normal, toEye)), power);

    /// Schlick's Fresnel reflectance, from `f0` head-on (0.04 for water/glass/plastic) to 1 at grazing angles.
    public float fresnel(float3 normal, float3 toEye, float f0 = 0.04) => f0 + (1.0 - f0) * pow(1.0 - saturate(dot(normal, toEye)), 5.0);

    /// Flips `normal` so it faces towards `toEye` (for two-sided surfaces).
    public float3 faceForward(float3 normal, float3 toEye) => dot(normal, toEye) < 0.0 ? -normal : normal;

    /// A matcap: the colour a lit studio ball would have where it faces the same way, from just
    /// the normal and the eye: `shadow` facing away, `base` side-on, `light` towards the upper
    /// left, a white sheen on top. Stylised and cheap: ceramic, clay, toys.
    public float3 matcap(float3 normal, float3 toEye, float3 shadow, float3 base, float3 light)
    {
        // The normal as the eye sees it: x right, y down on the screen.
        float3 side = normalize(cross(float3(0.0, -1.0, 0.0), toEye) + float3(1e-6, 0.0, 0.0));
        float3 up = cross(toEye, side);
        float2 m = float2(dot(normal, side), dot(normal, up));
        float t = saturate(dot(m, normalize(float2(-0.6, 0.6))) * 0.5 + 0.5);
        float3 rgb = t < 0.5 ? lerp(shadow, base, t * 2.0) : lerp(base, light, t * 2.0 - 1.0);
        float sheen = pow(saturate(1.0 - length(m - float2(-0.35, 0.4)) * 2.2), 4.0);
        return rgb + sheen * 0.6;
    }

    /// Cel shading: the diffuse light cut into `bands` flat steps.
    public float toon(float3 normal, float3 toLight, float bands = 3.0)
    {
        return floor(diffuse(normal, toLight) * bands + 0.5) / max(bands, 1.0);
    }
}
