// xanadu.pixel: the pixel a shader is on and the clock it runs by, with no bindings.
//
// What every look reads without being handed it: the quad it shades (Canvas), its pixel's input
// (ItemInput, kept in `shading` so shapes default to it), the clock (`time`, `dt`, `beat`) and the
// item's unit. Nothing here binds a resource, so the Spine imports it as a pure library
// (Docs/xslang/spine.md §8.1): its entries set the clock, and `itemInput(px, …)` (enterPixel) sets `shading`.
// The old stage (xanadu.stage) exports it and adds its bindings.
module pixel;

/// One corner of what is drawn, as an effect's `deform` sees it and changes it:
/// the vertex stage, before it lands on the target. Moving `position` moves the
/// shape; uv, colour and local travel on to `shade` as they are left.
public struct ItemVertex
{
    /// Where it lands on the target, in pixels (y down).
    public float2 position;
    /// Its UV: 0..1 across a rect.
    public float2 uv;
    /// Its colour, modulates included.
    public float4 colour;
    /// Where it is in the item's own space.
    public float2 local;
    /// The quad at rest it belongs to, on the target, before any deform: `rest.position`
    /// is the quad's middle (`v.rest.position + rotate(v.position - v.rest.position, a)`
    /// turns round it), `rest.centred` this corner's place on it from there. A box is its own
    /// rest whatever part of its texture it shows, so each glyph of a line of text is its own
    /// box (moving `rest.position` moves the glyph). Lines and untextured shapes, whose uv
    /// doesn't span them, give it no size.
    public Canvas rest;
    /// Its point in the item's mesh: triangles that share a corner share it, so it can
    /// seed per-point randomness that keeps the mesh joined.
    public uint index;
    /// How far into the screen it is, in pixels: 0 on the item's plane, more is farther.
    /// Where the effect's own triangles overlap, the nearest wins per pixel; left at 0
    /// they draw in order, later over earlier. It never moves the item past others:
    /// the effect keeps its place in the frame's draw order whatever its depth.
    public float depth;
    /// In a graph's draw, the 3D point it stands for (xanadu.mesh sets both): where it is in the
    /// world and which way it faces there, handed on across the triangle to its shade as
    /// `i.world` and `i.normal`. Zero everywhere else.
    public float3 world;
    public float3 normal;
};

/// A row of an XSlang pixel system (`system s each pixel px in image`): the texel the thread is on, and the item's
/// canvas there. `px.value` is the image's texel itself; the compiler writes it out as `image[px.at]`.
public struct Pixel
{
    /// The texel, from the image's top left.
    public uint2 at;
    /// The item's canvas at this pixel.
    public Canvas canvas;
    /// Where it is on the item, 0..1 across its box.
    public float2 uv;
    /// Where it lands on the target, in pixels.
    public float2 screenPixel;
    /// Where it lands on the target, 0..1: what sampleScreen and sampleDepth take.
    public float2 screenUv;

    public __init(uint2 at, Canvas canvas, float2 uv, float2 screenPixel, float2 screenUv)
    {
        this.at = at;
        this.canvas = canvas;
        this.uv = uv;
        this.screenPixel = screenPixel;
        this.screenUv = screenUv;
    }

    /// Pixels from the item's middle, along its sides: `canvas.centred`.
    public property float2 centred => canvas.centred;
    /// The item's width and height: `canvas.size`.
    public property float2 size => canvas.size;
    /// This texel's centre in pixels: `float2(at) + 0.5`.
    public property float2 here => float2(at) + 0.5;
}

/// The quad being drawn, as it lands on the target, in target pixels (y down).
/// Worked out from how uv changes from pixel to pixel, so it is exact for any
/// rect or quad whose uv runs 0..1 across it, turned or sheared, and the same
/// for every pixel of it; meaningless where uv doesn't run across the shape.
public struct Canvas
{
    /// Its width and height: the lengths of its two sides.
    public float2 size;
    /// Its centre.
    public float2 position;
    /// The corner where uv is (0, 0).
    public float2 corner;
    /// How far its width side is turned from the target's x axis, in radians, clockwise (y down).
    public float rotation;
    /// How far its height side leans from square, as a slope: 0 for a rect, 1 for 45°.
    public float shear;
    /// Its width side as a vector: where uv's x runs from 0 to 1.
    public float2 xAxis;
    /// Its height side as a vector: where uv's y runs from 0 to 1.
    public float2 yAxis;
    /// This pixel's place on the quad from its centre, in pixels along the quad's
    /// own sides (so turning the quad turns it too): what shapes sized by
    /// <c>size</c> want, e.g. <c>Box(c.size).filled(c.centred)</c>.
    public float2 centred;

    /// Width over height.
    public property float aspect => size.y > 0.0 ? size.x / size.y : 0.0;

    /// Where on the quad (as uv) a target pixel falls.
    public float2 uvAt(float2 pixel)
    {
        float2 d = pixel - corner;
        float det = xAxis.x * yAxis.y - yAxis.x * xAxis.y;
        if (abs(det) < 1e-9)
            return float2(0.0);
        return float2(d.x * yAxis.y - d.y * yAxis.x, xAxis.x * d.y - xAxis.y * d.x) / det;
    }

    /// The target pixel at a place on the quad (as uv): uvAt the other way.
    public float2 pixelAt(float2 uv) => corner + uv.x * xAxis + uv.y * yAxis;
};

/// One thread of a mesh draw (`each meshlet m (corners, triangles)`): the draw's
/// function places corner `m.thread` and joins triangle `m.thread` (each only while the thread is under the draw's
/// count of it). `corner` comes on the item's middle with `rest` its quad, so `m.place(uv)` puts it on the quad.
public struct MeshPart
{
    /// Which corner and which triangle this thread makes.
    public uint thread;
    /// The corner it places: everything a draw's corner function sees.
    public ItemVertex corner;
    /// The triangle it joins, as three of the group's corners.
    public uint3 triangle;
    /// Which of its cell's workgroups this is, when a count launched several: 0 up to what the count gave.
    public uint nth;
    /// Set by a first-person view (`m.seen(world, normal, eye)`): the corner in the eye's own space, x and y pixels at
    /// the lens (x right, y down), z how far ahead. The GPU then divides by z itself: triangles are cut at the near
    /// plane instead of folding behind the eye, and what they carry blends in perspective.
    public float3 eyeSpace;
    public bool perspective;

    /// Puts the corner on the item's quad at `uv` (0..1 across and down), uv and all.
    [mutating] public void place(float2 uv)
    {
        corner.uv = uv;
        corner.position = corner.rest.pixelAt(uv);
        corner.local = uv * corner.rest.size;
    }
};

/// What a fragment effect sees for its pixel.
public struct ItemInput
{
    /// The draw's UV: 0..1 across a rect, or whatever the triangles carry.
    public float2 uv;
    /// The vertex colour (modulates included) times the item's texture: Godot's COLOR.
    public float4 colour;
    /// The vertex colour alone.
    public float4 vertexColour;
    /// The pixel's position in the item's own space: Godot's VERTEX.
    public float2 local;
    /// The pixel's position on the target, 0..1: Godot's SCREEN_UV.
    public float2 screenUv;
    /// The pixel's position on the target, in pixels.
    public float2 pixel;
    /// How far into the screen this pixel is, in pixels (as ItemVertex.depth): a graph's draw
    /// gives it, so its shade can write it to an image. 0 everywhere else.
    public float depth;
    /// In a graph's draw, the world point and the way the surface faces there, blended across
    /// the triangle from what its vertex stage set (ItemVertex.world, normal): xanadu.mesh's
    /// draws light with them. Zero everywhere else; normalize the normal before using it.
    public float3 world;
    public float3 normal;
    /// Seconds since the game started; the global `time` is the same, and reaches everywhere.
    public float time;
    /// Screen pixels per item unit, never 0; the global `unit` is the same.
    public float unit;
    /// The quad being drawn on the target: size, position, rotation, shear, in pixels.
    /// After a `deform` it follows the moved corners, so shapes drawn with it bend with them:
    /// `centred` runs with uv across the whole bent mesh in the quad's own `size` (rest's),
    /// so they stay whole. Anything that wants the quad as it was comes through `rest`.
    public Canvas canvas;
    /// The quad at rest, as it was before `deform` moved its corners (an elastic band before
    /// the pull), and this pixel's true place on it: shapes drawn at `rest.centred` stay
    /// straight on the target while the mesh bends (the bent mesh still bounds what shows).
    /// The same as `canvas` without a `deform`.
    public Canvas rest;

    /// `units` of the item as pixels, never under `least`: a line two units wide is i.pixels(2, 1).
    public float pixels(float units, float least = 0.0) => max(units * unit, least);
};

/// A canvas from its two sides, its uv-(0, 0) corner, and this pixel's uv on it.
/// @hidden
public Canvas canvasFrom(float2 xAxis, float2 yAxis, float2 corner, float2 uv)
{
    Canvas c;
    c.xAxis = xAxis;
    c.yAxis = yAxis;
    c.size = float2(length(xAxis), length(yAxis));
    c.corner = corner;
    c.position = corner + 0.5 * (xAxis + yAxis);
    c.centred = (uv - 0.5) * c.size;
    c.rotation = atan2(xAxis.y, xAxis.x);
    float2 along = xAxis / max(c.size.x, 1e-9);
    float2 across = float2(-along.y, along.x);
    float upright = dot(yAxis, across);
    c.shear = abs(upright) > 1e-9 ? dot(yAxis, along) / upright : 0.0;
    return c;
}

/// A canvas for a pixel where uv doesn't run across anything: all zeros at the pixel.
/// @hidden
public Canvas noCanvas(float2 pixel)
{
    Canvas c;
    c.size = float2(0.0); c.position = pixel; c.corner = pixel;
    c.rotation = 0.0; c.shear = 0.0; c.xAxis = float2(0.0); c.yAxis = float2(0.0); c.centred = float2(0.0);
    return c;
}

/// The quad under a pixel: uv's change per target pixel, inverted, gives the
/// quad's sides in pixels, and walking back from this pixel by its uv gives the corner.
public Canvas canvasOf(float2 pixel, float2 uv)
{
    float2 perX = ddx(uv), perY = ddy(uv);
    float det = perX.x * perY.y - perY.x * perX.y;
    if (abs(det) < 1e-12)
        return noCanvas(unviewed(pixel));
    // Per target pixel, so through the camera's zoom: the quad as drawn has sides that much shorter.
    float2 xAxis = float2(perY.y, -perX.y) / det;
    float2 yAxis = float2(-perY.x, perX.x) / det;
    return canvasFrom(xAxis / camera.z, yAxis / camera.z, unviewed(pixel - xAxis * uv.x - yAxis * uv.y), uv);
}

/// The pixel being shaded: input() keeps it here, so shapes can default to it
/// (`circle.filled()` is `circle.filled(canvas.centred)`).
/// @hidden
public static ItemInput shading = {};

/// Whether the pixel's triangle faces the screen as it was built (the GPU's own winding test):
/// false where a bend turned it over. Set by the fragment wrappers; true in compute.
/// @hidden
public static bool frontFacing = true;

/// Seconds since the game started, the same clock as frame.time, for any
/// shader and any function it calls: no need to pass it down. Set before
/// `shade` runs, and before `update` for kept state.
public static float time = 0.0;

/// Seconds since the last frame, for passes that move things on:
/// 0 while the clock stands still.
public static float dt = 0.0;

/// Which copy a draw is on: 0, unless its system's domain gives copies (`each i < n`, a list's
/// rows, a query's entities, or a count a system wrote on the GPU).
public static uint copy = 0;

/// Which of its copy's mesh workgroups a mesh draw with `task:` is on: 0 up to what the task gave
/// that copy, less than 256. 0 everywhere else.
public static uint launch = 0;

/// The shader IDE's preview camera on what lands on the frame: a point drawn at p shows at
/// p * camera.z + camera.xy, and input() hands the shade the pixel back where it was drawn,
/// so no stack sees it (images it reads by pixel show magnified). (0, 0, 1) everywhere else;
/// the wrappers set it for draws onto the frame when the IDE asks (Slang/PreviewCamera.cs).
/// @hidden
public static float3 camera = float3(0.0, 0.0, 1.0);

/// Where a point drawn at `p` shows, through the camera.
/// @hidden
public float2 viewed(float2 p) => p * camera.z + camera.xy;

/// Where what shows at `p` was drawn: the camera undone.
/// @hidden
public float2 unviewed(float2 p) => (p - camera.xy) / camera.z;

/// The item's box a mesh draw draws in, in pixels: set in its task and mesh stages, so a task can
/// lay copies out over it (a Cell of each: grid). 0 everywhere else.
public static float2 boxSize = float2(0.0);

/// Which triangle of a draw's grid the pixel is on (its first corner's number / 3), set in a
/// draw's shade: with `copy`, one triangle of a mesh pool's page. 0 everywhere else.
public static uint drawnTriangle = 0;

/// Where a pixel pass's thread sits in its tile (a GPU work group): its pixel's place in the tile,
/// the tile's place among the box's tiles, its place as one number
/// (`thread.y * width + thread.x`) for handing out shares of groupshared work, how many
/// threads a tile holds, and the tile's pixels on the target (`low` to `high`, corners).
public struct Group
{
    public uint2 thread;
    public uint2 place;
    public uint index;
    public uint threads;
    public float2 low;
    public float2 high;
    /// The texel this thread works on in the item's images, which cover the item's box from its top
    /// left: where a pixel pass reads and writes them (`colour[group.pixel] = …`). Its place on the
    /// target is `i.pixel`.
    public uint2 pixel;
};

/// The pixel-pass thread running now (all zeros elsewhere).
public static Group group = {};

/// Where a [Pass]'s thread sits: its place in its work group (`thread`, from 0 to the
/// pass's threads) and the group's place among the dispatch's (`group`), for handing out
/// groupshared work. A library's passes read it as the stack's own do.
public struct Dispatch
{
    public uint thread;
    public uint group;
};

/// The [Pass] thread running now (all zeros elsewhere).
public static Dispatch dispatch = {};

/// Waits for every thread in the workgroup and makes their memory writes visible to each other.
public void sync() { AllMemoryBarrierWithGroupSync(); }

/// Music beats since the music started, for `clock.beats`: from the song's
/// timing in a level, from its timeline in the shader editor.
public static float beat = 0.0;

/// Screen pixels per item unit for the item being drawn, never 0: an item's sizes in its own
/// units times this are pixels. Set before `deform` and `shade` run (i.unit is the same).
public static float unit = 1.0;

/// A Spine fragment's input as a look's `ItemInput`, kept in `shading` so shapes default to its pixel: `uv`
/// 0..1 across the quad, `centred` the pixel's place from the quad's middle along its sides, `size` the
/// quad's sides, `pixel` and `screenUv` where it lands on the target, `colour` what the item modulates
/// it by, and `unit` screen pixels per item unit (never 0).
public ItemInput enterPixel(float2 uv, float2 centred, float2 size, float2 pixel, float2 screenUv, float4 colour, float units)
{
    ItemInput i;
    i.uv = uv;
    i.colour = colour;
    i.vertexColour = colour;
    i.local = centred;
    i.pixel = pixel;
    i.screenUv = screenUv;
    i.depth = 0.0;
    i.world = float3(0.0);
    i.normal = float3(0.0);
    i.time = time;
    unit = max(units, 1e-4);
    i.unit = unit;
    Canvas c = noCanvas(pixel);
    c.size = size;
    c.xAxis = float2(size.x, 0.0);
    c.yAxis = float2(0.0, size.y);
    c.position = pixel - centred;
    c.corner = c.position - 0.5 * size;
    c.centred = centred;
    i.canvas = c;
    i.rest = c;
    shading = i;
    return i;
}
