// ui.spatial: 2D UI trees placed in 3D space, culled, drawn as mesh quads, and hit-tested against a 3D pointer ray.
//
// A `UiPlane` holds a 2D UI panel's 3D frame (top-left origin + scale, right/down/out axes, and tree-space top-left).
// `Aim` turns the screen pointer (or captured crosshair, with drag tracking) into a 3D `Ray`. `Pick` reduces nearest
// hits across GPU threads atomically, and `rowHitDistance` / `sliderFraction` test and drag `ui.layout` rows on a plane.
module spatial;
import xanadu.stage;
import xanadu.store;
import xanadu.space;
import xanadu.march;
import xanadu.mesh;
import ui.rect;
import ui.input;
import ui.screen;
import ui.layout;

/// Distance bits representing no hit (+infinity).
public static const uint NoHit = 0x7F800000;
/// Distance representing no hit (+infinity).
public float noHit() => asfloat(NoHit);
/// Row index representing no hit.
public static const uint NoRow = 0xFFFFFFFF;
/// Rows per meshlet page (32 quads = 128 corners, 64 triangles).
public static const uint QuadsPerPage = 32;

/// A 2D UI panel placed in 3D space: its top-left corner and scale (origin.w), its right, down and out (normal) axes,
/// and where its top-left sits in the UI tree's own 2D space.
public struct UiPlane
{
    public float4 origin;
    public float4 right;
    public float4 down;
    public float4 out;
    public float4 topLeft;

    /// Builds a plane centred at `centre`, facing `out` with downward axis `down`, for a panel `size` big scaled by `scale`.
    public static UiPlane make(float3 centre, float3 out, float3 down, float2 size, float scale, float2 topLeft)
    {
        float2 standing = size * scale;
        float3 right = cross(out, down);
        UiPlane p;
        p.origin = float4(centre - right * standing.x * 0.5 - down * standing.y * 0.5, scale);
        p.right = float4(right, 0.0);
        p.down = float4(down, 0.0);
        p.out = float4(out, 0.0);
        p.topLeft = float4(topLeft, 0.0, 0.0);
        return p;
    }

    /// Standing upright with its foot on `foot` (y down), facing `facing`.
    public static UiPlane upright(float3 foot, float3 facing, float2 size, float scale, float2 topLeft)
    {
        float3 centre = foot - float3(0.0, size.y * scale * 0.5, 0.0);
        return make(centre, facing, float3(0.0, 1.0, 0.0), size, scale, topLeft);
    }

    /// Tilted downward by `tip` radians from upright, centred at `centre`, facing `facing`.
    public static UiPlane tilted(float3 centre, float3 facing, float tip, float2 size, float scale, float2 topLeft)
    {
        float c = cos(tip), s = sin(tip);
        float3 out = facing * c + float3(0.0, 1.0, 0.0) * s;
        float3 down = float3(0.0, 1.0, 0.0) * c - facing * s;
        return make(centre, out, down, size, scale, topLeft);
    }

    /// Lying flat facing up (y down), centred at `centre`, reading along `down`.
    public static UiPlane flat(float3 centre, float3 down, float2 size, float scale, float2 topLeft)
        => make(centre, float3(0.0, -1.0, 0.0), down, size, scale, topLeft);

    /// Tree-space point `p`, `depthOffset` world units out along `out`, in 3D world space.
    public float3 toWorld(float2 p, float depthOffset = 0.0)
    {
        float2 local = (p - topLeft.xy) * origin.w;
        return origin.xyz + right.xyz * local.x + down.xyz * local.y + out.xyz * depthOffset;
    }

    /// Where `ray` crosses the plane `depthOffset` out from this surface, in UI tree space, and how far along the ray
    /// (`t <= 0` when missed, parallel, or behind the ray origin).
    public float2 crossing(Ray ray, float depthOffset, out float t)
    {
        float3 face = origin.xyz + out.xyz * depthOffset;
        t = ray.plane(face, out.xyz);
        float3 off = ray.at(t) - face;
        return topLeft.xy + float2(dot(off, right.xyz), dot(off, down.xyz)) / origin.w;
    }

    /// Whether `ray` intersects the oriented 3D slab `[0..standing.x, 0..standing.y, 0..maxZ]` padded by `padXY` / `padZ`.
    public bool hitsSlab(Ray ray, float2 standing, float maxZ, float2 padXY = float2(4.0, 4.0), float padZ = 1.0)
    {
        float3 rel = ray.origin - origin.xyz;
        float3 o = float3(dot(rel, right.xyz), dot(rel, down.xyz), dot(rel, out.xyz));
        float3 d = float3(dot(ray.direction, right.xyz), dot(ray.direction, down.xyz), dot(ray.direction, out.xyz));
        float3 bmin = float3(-padXY, -padZ);
        float3 bmax = float3(standing + padXY, maxZ + padZ);

        float tMin = 0.0, tMax = 1e30;
        for (uint axis = 0; axis < 3; axis++)
        {
            float da = axis == 0 ? d.x : axis == 1 ? d.y : d.z;
            float oa = axis == 0 ? o.x : axis == 1 ? o.y : o.z;
            float lo = axis == 0 ? bmin.x : axis == 1 ? bmin.y : bmin.z;
            float hi = axis == 0 ? bmax.x : axis == 1 ? bmax.y : bmax.z;
            if (abs(da) < 1e-6)
            {
                if (oa < lo || oa > hi)
                    return false;
            }
            else
            {
                float inv = 1.0 / da;
                float t0 = (lo - oa) * inv;
                float t1 = (hi - oa) * inv;
                tMin = max(tMin, min(t0, t1));
                tMax = min(tMax, max(t0, t1));
            }
        }
        return tMax >= tMin;
    }

    /// Conservative frustum test of this plane's 3D slab against `eye` for a view `screenSize` big.
    public bool visibleTo(Eye eye, float2 screenSize, float2 standing, float maxZ, float margin = 1.15)
        => eye.seesBox(origin.xyz, right.xyz * standing.x, down.xyz * standing.y, out.xyz * maxZ, screenSize, margin);

    /// Populates one corner and triangle of a 4-corner / 2-triangle meshlet quad for laid-out row `row` on this plane.
    public MeshPart rowQuad(MeshPart m, LayoutRows rows, uint row, float depthOffset, Eye eye)
    {
        MeshPart o = m;
        uint t = o.thread;
        float2 uv = float2(t & 1, (t >> 1) & 1);
        Rectangle box = rows.laidBoxes[row];
        float2 world2 = rows.worlds[row].world().place.apply(lerp(box.min, box.max, uv));
        o.seen(toWorld(world2, depthOffset), out.xyz, eye);
        o.corner.uv = uv;
        o.corner.local = (uv - 0.5) * box.size();
        uint first = (t / 2) * 4;
        o.triangle = (t & 1) == 0 ? uint3(first, first + 1, first + 2) : uint3(first + 1, first + 3, first + 2);
        return o;
    }

    /// Where `ray` meets row `row` on this plane: coordinates from the row's laid box centre, and the 3D world point.
    public float2 rowLocalAt(LayoutRows rows, uint row, float depthOffset, Ray ray, out float3 world)
    {
        float t;
        float2 p = crossing(ray, depthOffset, t);
        world = ray.at(t);
        Rectangle box = rows.laidBoxes[row];
        return rows.worlds[row].world().place.undo(p) - box.centre();
    }

    /// Same as `rowLocalAt` for screen pixel `at` in a view `size` big, plus finite-difference pixel softness `aa`
    /// (for compute shading where `fwidth` is unavailable).
    public float rowAaAt(LayoutRows rows, uint row, float depthOffset, float2 at, float2 size, Eye eye,
        out float2 local, out float3 world)
    {
        float3 unused;
        local = rowLocalAt(rows, row, depthOffset, eye.ray(at, size), world);
        float2 dx = rowLocalAt(rows, row, depthOffset, eye.ray(at + float2(1.0, 0.0), size), unused) - local;
        float2 dy = rowLocalAt(rows, row, depthOffset, eye.ray(at + float2(0.0, 1.0), size), unused) - local;
        return max(length(abs(dx) + abs(dy)), 1e-3);
    }
};

/// A 3D pointer aim: the world ray and where on the `Screen` it aims (for drawing a reticle or tracking a drag).
public struct Aim
{
    public Ray ray;
    public float2 pixel;

    /// The default aim pixel on `s`: its centre when captured, the pointer when free.
    public static float2 screenPixel(Screen s) => cursor.captured ? s.size * 0.5 : s.at;

    /// Builds an aim through `pixel` of `s` from `eye`.
    public static Aim fromScreen(Screen s, Eye eye, float2 pixel)
    {
        Aim a;
        a.ray = eye.ray(pixel, s.size);
        a.pixel = pixel;
        return a;
    }

    /// Builds an aim through the default pointer/crosshair pixel of `s` from `eye`.
    public static Aim fromScreen(Screen s, Eye eye) => fromScreen(s, eye, screenPixel(s));

    /// Whether a primary press began this frame on `s` (captured anywhere, or free inside `s`).
    public static bool pressed(Screen s) => cursor.captured ? cursor.pressed(buttons.left) : s.grabbed(s.rect);

    /// Vector from this aim's dot to canvas pixel `pixelAt`, for painting a reticle.
    public float2 cursorOffset(float2 pixelAt, float2 canvasSize, float2 screenSize)
        => pixelAt + 0.5 - pixel * canvasSize / screenSize;
};

/// Updates the aim pixel while a 3D control is held: when captured and `tracksMotion` is true (e.g. a slider), mouse
/// motion moves `grabPixel` instead of turning the view; when free, `grabPixel` follows the pointer.
public float2 dragAimPixel(Screen s, inout float2 grabPixel, bool active, bool tracksMotion)
{
    float2 pixel = Aim.screenPixel(s);
    if (!active)
        return pixel;
    if (cursor.captured && tracksMotion)
        grabPixel = clamp(grabPixel + cursor.moved / s.scale, float2(0.0), s.size);
    else if (!cursor.captured)
        grabPixel = s.at;
    return cursor.captured && !tracksMotion ? pixel : grabPixel;
}

/// Held 3D control state: which row, its application-defined kind, where its tracked aim pixel sits on the `Screen`,
/// and whether it is active. Store in a `resource Grab grab;`.
public struct Grab
{
    public uint row;
    public uint kind;
    public float2 pixel;
    public uint active;

    /// Whether row `r` is the control currently held.
    public bool holding(uint r) => active != 0 && row == r;

    /// Whether a control of `k` is currently held.
    public bool holdingKind(uint k) => active != 0 && kind == k;

    /// Computes this frame's aim pixel on `s`, updating `pixel` while held (`tracksMotion`: mouse moves dot when captured).
    [mutating]
    public float2 aimPixel(Screen s, bool tracksMotion) => dragAimPixel(s, pixel, active != 0, tracksMotion);

    /// Begins holding row `r` of kind `k` at screen pixel `at`.
    [mutating]
    public void begin(uint r, uint k, float2 at)
    {
        active = 1;
        row = r;
        kind = k;
        pixel = at;
    }

    /// Releases the grab once `button` is no longer held.
    [mutating]
    public void releaseIfUp(uint button = buttons.left)
    {
        if (active != 0 && !cursor.held(button))
            active = 0;
    }
};

/// Per-material visible meshlet page lists (`QuadsPerPage` quads per page) for frustum-culled 3D UI draws.
/// Declare as `block QuadPages pages[Looks, RowStride, MostPages];`, or fill from lists of your own.
[Block(looks, rowStride, maxPages)]
public struct QuadPages
{
    public uint looks, rowStride, maxPages;
    [Size(looks)] public List<uint> counts;
    [Size(looks * maxPages)] public List<uint2> pages;
    [Size(looks * rowStride)] public List<uint> rows;

    /// Clears visible page counts for all `looks` materials before culling.
    public void clear()
    {
        for (uint m = 0; m < looks; m++)
            counts[m] = 0;
    }

    /// Clears visible page counts for `materials` materials before culling.
    public void clear(uint materials)
    {
        for (uint m = 0; m < materials; m++)
            counts[m] = 0;
    }

    /// Records row `row` at slot `at` of `material`'s row table.
    public void setRow(uint material, uint at, uint row) { rows[material * rowStride + at] = row; }

    /// Appends pages for a contiguous range `[start, start + count)` of rows in `material`.
    public void emit(uint material, uint start, uint count)
    {
        if (count == 0)
            return;
        uint n = (count + QuadsPerPage - 1) / QuadsPerPage;
        uint slot;
        InterlockedAdd(counts[material], n, slot);
        for (uint pg = 0; pg < n; pg++)
        {
            if (slot + pg < maxPages)
                pages[material * maxPages + slot + pg] = uint2(start + pg * QuadsPerPage, min(QuadsPerPage, count - pg * QuadsPerPage));
        }
    }

    /// Number of visible workgroups (pages) to launch for `material`.
    public uint pageCount(uint material) => min(counts[material], maxPages);

    /// Row index for the `nth` quad in `pageIndex` of `material`.
    public uint rowOf(uint material, uint pageIndex, uint nth)
    {
        uint start = pages[material * maxPages + pageIndex].x;
        return rows[material * rowStride + start + nth];
    }

    /// Row index for fragment triangle `tri` in `pageIndex` of `material`.
    public uint drawnRow(uint material, uint pageIndex, uint tri) => rowOf(material, pageIndex, tri / 2);

    /// Vertex and triangle counts `(4 * k, 2 * k)` for `pageIndex` of `material`.
    public uint2 quadCounts(uint material, uint pageIndex)
    {
        uint k = pages[material * maxPages + pageIndex].y;
        return uint2(4 * k, 2 * k);
    }
};

/// Anti-aliasing width in quad-local pixels for a fragment shader shading a 3D UI quad.
public float quadAa(float2 local) => max(length(fwidth(local)), 1e-3);

/// Atomic nearest-hit picker backed by a 2-uint list (`[0]` = nearest distance float bits, `[1]` = winning row or `NoRow`).
/// Declare as `block Pick pick;`, or wrap your own 2-uint list with `Pick(picked)`.
[Block]
public struct Pick
{
    [Size(2)] public List<uint> picked;

    /// Clears this frame's hit to nothing.
    public void clear()
    {
        picked[0] = NoHit;
        picked[1] = NoRow;
    }

    /// Pass 1: records `distance` if nearer than any seen so far.
    public void test(float distance)
    {
        uint d = asuint(distance);
        if (d < NoHit)
            InterlockedMin(picked[0], d);
    }

    /// Whether pass 1 found any hit.
    public bool hasHit() => picked[0] < NoHit;

    /// Pass 2: claims the winning row if `distance` matches the nearest hit.
    public void claim(uint row, float distance)
    {
        uint best = picked[0];
        if (best < NoHit && asuint(distance) == best)
            picked[1] = row;
    }

    /// The row hit this frame, or `NoRow`.
    public uint row() => picked[1];
};

/// Distance along `ray` where it hits laid-out row `row` on `plane` at `depthOffset`, or `+inf` (`noHit()`) on miss.
public float rowHitDistance(LayoutRows rows, uint row, UiPlane plane, float depthOffset, Ray ray)
{
    float t;
    float2 p = plane.crossing(ray, depthOffset, t);
    if (!(t > 0.0))
        return noHit();
    return rowHolds(rows, row, p) ? t : noHit();
}

/// Intersects `ray` with slider row `row` on `plane` at `depthOffset`, returning true and its 0..1 horizontal `fraction`.
public bool sliderFraction(LayoutRows rows, uint row, UiPlane plane, float depthOffset, Ray ray, out float fraction)
{
    float t;
    float2 p = plane.crossing(ray, depthOffset, t);
    if (!(t > 0.0))
    {
        fraction = 0.0;
        return false;
    }
    Rectangle box = rows.laidBoxes[row];
    float x = pointedAt(rows.worlds[row].world(), p, box.size()).local.x - box.min.x;
    fraction = saturate(x / max(box.size().x, 1.0));
    return true;
}
