// xanadu.stage, contract version 1 (Docs/host.md §3).
//
// What the host's vertex stage hands every fragment effect, and the resources
// every effect can read. Only ever add to it: effects written against v1 must
// keep compiling.
//
// Bindings follow SDL_GPU's SPIR-V layout: fragment samplers in set 2, fragment
// uniform buffers in set 3. The host owns samplers 0 (the item's texture), 1
// (the screen copy, see sampleScreen) and 2 (the depth, see sampleDepth) and
// uniform buffer 0 (the frame); an effect's own textures start at sampler 3 and its values live in uniform
// buffer 1, a struct named however it likes. The globals come after the last
// sampler, as storage buffers the host places (see `Global` below):
//
//     struct Params { [Default(1)] float speed; float4 tint; };
//     [[vk::binding(1, 3)]] ConstantBuffer<Params> params;
//     [[vk::binding(3, 2)]] Sampler2D notes;      // in an XSlang stack: texture notes;
//
// Values a material doesn't set take the field's [Default(...)], else zero.
//
// A level shader slot holds just an effect body: global uniforms and `shade`, which takes the quad
// (`Canvas canvas`), the rest of the pixel's input (`ItemInput i`), both, or
// neither. The host wraps it with this import and an entry point that passes
// what shade asked for, and binds its globals to uniform buffer 1:
//
//     [Default(0.5)] uniform float strength;
//     uniform float4 tint;
//     float4 shade(ItemInput i) => i.colour * tint * strength;
//     float4 shade(Canvas canvas) => tint * (canvas.centred.x > 0 ? 1 : 0);
//
// A body may also declare `ItemVertex deform(ItemVertex v)`: its own vertex
// stage, run on every corner before it lands. It sees the same globals (time,
// beat, and every [Global] buffer) and the same values; of the textures it can
// read only the depth (sampleDepth).
//
//     ItemVertex deform(ItemVertex v) { v.position.y += sin(time * 4 + v.uv.x * 6) * 8; return v; }
//
// A rect has four corners; [Grid(columns, rows)] on deform cuts it into cells.
module stage;
__exported import xanadu.store;
__exported import xanadu.attributes;

/// @hidden
public static const int VERSION = 1;

/// What the vertex stage passes on, in this order (varyings match by position).
public struct ItemVaryings
{
    public float4 position : SV_Position;
    public float2 uv : TEXCOORD0;
    public float4 colour : COLOR0;
    public float2 local : TEXCOORD1;
    /// Where the corner was before `deform` moved it, in target pixels: blended across
    /// the triangle like uv, it gives `rest`, the quad as it was. Where it landed, without one.
    public float2 rest : TEXCOORD2;
    /// Which copy of the item this is: a pool's item index, a counted draw's copy, 0 for everything else.
    public nointerpolation uint instance : TEXCOORD3;
};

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

/// Per-frame values the host sets once.
public struct Frame
{
    public float2 screen;
    public float time;
    /// 1 when the item's texture holds premultiplied colour (a buffered group's
    /// image); input() and sampleItem() hand effects straight colour either way.
    public float itemPremultiplied;
    /// Music beats since the music started, from whoever plays it (the game: its song's timing).
    public float beat;
    /// Screen pixels per item unit for the item being drawn: the host sets it (1 when the item has none).
    public float unit;
};

[[vk::binding(0, 2)]] public Sampler2D itemTexture;
// Canonical fragment bindings; vertex and compute stages remap these in SPIR-V (SpirvBindings)
// so every stage shares one precompiled library.
[[vk::binding(1, 2)]] public Sampler2D screenTexture;
[[vk::binding(2, 2)]] public Sampler2D depthTexture;
[[vk::binding(0, 3)]] public ConstantBuffer<Frame> frame;

/// The quad being drawn, as it lands on the target, in target pixels (y down).
/// Worked out from how uv changes from pixel to pixel, so it is exact for any
/// rect or quad whose uv runs 0..1 across it, turned or sheared, and the same
/// for every pixel of it; meaningless where uv doesn't run across the shape.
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

/// @hidden
public Canvas canvasOf(ItemVaryings v) => canvasOf(v.position.xy, v.uv);

/// The quad at rest under a pixel: on the quad before `deform`, the rest position is
/// corner + xAxis * uv.x + yAxis * uv.y, and blending keeps that true on every bent
/// triangle, so how rest and uv change from pixel to pixel gives the sides exactly
/// (rest's change times uv's change inverted). This pixel's true place is then where the
/// target pixel falls on that quad. Where the bent triangle is too thin to say, `bent`.
/// @hidden
public Canvas restCanvasOf(ItemVaryings v, Canvas bent)
{
    float2 uvX = ddx(v.uv), uvY = ddy(v.uv);
    float2 restX = ddx(v.rest), restY = ddy(v.rest);
    float det = uvX.x * uvY.y - uvY.x * uvX.y;
    if (abs(det) < 1e-12)
        return bent;
    float2 xAxis = (restX * uvY.y - restY * uvX.y) / det;
    float2 yAxis = (restY * uvX.x - restX * uvY.x) / det;
    float2 corner = v.rest - xAxis * v.uv.x - yAxis * v.uv.y;
    Canvas c = canvasFrom(xAxis, yAxis, corner, v.uv);
    c.centred = (c.uvAt(unviewed(v.position.xy)) - 0.5) * c.size;
    return c;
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

/// An image read between its texels as a sampler's linear filter does: `at` in texels (the
/// first texel's centre is 0.5), clamped to the `size` texels it covers. For an image read at
/// another size than it was made, such as a quarter-size glow shown over the whole box.
public float4 filtered(Image<float4> image, float2 at, float2 size)
{
    float2 p = clamp(at - 0.5, 0.0, max(size - 1.0, 0.0));
    int2 a = int2(floor(p));
    int2 b = min(a + 1, int2(size) - 1);
    float2 f = p - float2(a);
    return lerp(lerp(image[a], image[int2(b.x, a.y)], f.x), lerp(image[int2(a.x, b.y)], image[b], f.x), f.y);
}

/// An image read between its texels, as `filtered` reads it (`at` in texels, clamped to the `size` texels
/// it covers), but through the GPU's own bilinear filter in a pixel system: one fetch instead of four.
/// Anywhere else it is `filtered`. The image is named directly: sampled(glow, at, size).
public float4 sampled(Image<float4> image, float2 at, float2 size) => filtered(image, at, size);

/// A mipmapped float4 image read at `at`, clamped inside `size`, at mip level `lod`.
public float4 sampled(Image<float4> image, float2 at, float2 size, float lod) => filtered(image, at, size);

/// A single-channel or [Depth] image read at `at`, clamped inside `size` (hardware-sampled in pixel systems and draws).
public float4 sampled(Image<float> image, float2 at, float2 size) =>
    float4(image[uint2(clamp(at, 0.0, max(size - 1.0, 0.0)))], 0.0, 0.0, 1.0);

/// A two-channel image read at `at`, clamped inside `size` (hardware-sampled in pixel systems and draws).
public float4 sampled(Image<float2> image, float2 at, float2 size) =>
    float4(image[uint2(clamp(at, 0.0, max(size - 1.0, 0.0)))], 0.0, 1.0);

/// A 3D volume image read at normalized `uvw` and mip `lod` (hardware-sampled in pixel systems and draws).
public float4 sampled(Image3D<float4> image, float3 uvw, float lod = 0.0)
{
    uint w = 0, h = 0, d = 0;
    image.GetDimensions(w, h, d);
    return image[uint3(clamp(uvw * float3(w, h, d), 0.0, max(float3(w, h, d) - 1.0, 0.0)))];
}

/// A 2D array image read at normalized `uv`, slice `layer`, and mip `lod` (hardware-sampled in pixel systems and draws).
public float4 sampled(ImageArray<float4> image, float2 uv, float layer, float lod = 0.0)
{
    uint w = 0, h = 0, layers = 0;
    image.GetDimensions(w, h, layers);
    return image[uint3(uint2(clamp(uv * float2(w, h), 0.0, max(float2(w, h) - 1.0, 0.0))), uint(clamp(layer, 0.0, max(float(layers) - 1.0, 0.0))))];
}

/// A float4 image read through the GPU's filter: what sampled(image) hands out in a pixel system,
/// to pass to helpers. Read it with at(texel, size), as sampled(image, at, size) reads.
///     float4 blurred(Sampled image, float2 at, float2 size) => image.at(at + 1, size) + image.at(at - 1, size);
///     glow[group.pixel] = blurred(sampled(soft), at, size);
public struct Sampled
{
    /// @hidden
    public Sampler2D<float4> texture;

    /// The image between its texels at `texel` (texels, the first's centre 0.5), clamped inside the `size` it covers.
    public float4 at(float2 texel, float2 size, float lod = 0.0)
    {
        uint w = 0, h = 0;
        texture.GetDimensions(w, h);
        float2 p = clamp(texel, 0.5, max(size - 0.5, 0.5));
        return texture.SampleLevel(p / float2(w, h), lod);
    }
}

/// What sampled(image) is in a pixel system: the image's sampler as a handle.
/// @hidden
public Sampled xanaduHandle(Sampler2D<float4> texture)
{
    Sampled handle;
    handle.texture = texture;
    return handle;
}

/// What sampled(image, at, size) is in a pixel system or a draw: the image's sampler, read at `at` clamped inside `size`.
/// @hidden
public float4 xanaduSampled(Sampler2D<float4> image, float2 at, float2 size, float lod = 0.0) => xanaduHandle(image).at(at, size, lod);

/// What sampled(image3d, uvw, lod) is in a pixel system or a draw.
/// @hidden
public float4 xanaduSampled(Sampler3D<float4> image, float3 uvw, float lod = 0.0) => image.SampleLevel(uvw, lod);

/// What sampled(imageArray, uv, layer, lod) is in a pixel system or a draw.
/// @hidden
public float4 xanaduSampled(Sampler2DArray<float4> image, float2 uv, float layer, float lod = 0.0) => image.SampleLevel(float3(uv, layer), lod);

/// Sets the globals (time, beat) from the frame for a vertex stage, as input()
/// does for a pixel.
/// @hidden
public void vertexClock()
{
    time = frame.time;
    beat = frame.beat;
    unit = max(frame.unit, 1e-4);
}

/// The shader editor's triangle overlay: drawn line-filled through the effect's own
/// vertex stage, so every triangle's edges show where its corners landed.
/// @hidden
public float4 overlayTriangles(ItemInput i)
{
    return float4(1.0, 1.0, 1.0, 0.85);
}

/// The shader editor's uv overlay: lines where u (red) and v (green) are 0 (solid)
/// and 1 (dashed), from the uv the vertex stage handed on, so a deform that moves
/// or scales uv moves the lines with it.
/// @hidden
public float4 overlayUvLines(ItemInput i)
{
    // About 1.5 pixels either side of each line, whatever uv's scale on screen.
    float2 width = max(fwidth(i.uv), float2(1e-6)) * 1.5;
    float2 near0 = 1.0 - saturate(abs(i.uv) / width);
    float2 near1 = 1.0 - saturate(abs(i.uv - 1.0) / width);
    float dash = step(0.5, frac((i.pixel.x + i.pixel.y) / 12.0));
    float u = max(near0.x, near1.x * dash);
    float v = max(near0.y, near1.y * dash);
    float3 rgb = (u * float3(1.0, 0.3, 0.3) + v * float3(0.3, 1.0, 0.4)) / max(u + v, 1e-6);
    return float4(rgb, max(u, v));
}

/// What the vertex stage passes on for a corner where it lands.
/// @hidden
public ItemVaryings varyings(ItemVertex v)
{
    ItemVaryings o;
    float2 ndc = viewed(v.position) / frame.screen * 2.0 - 1.0;
    o.position = float4(ndc.x, -ndc.y, 0.0, 1.0);
    o.uv = v.uv;
    o.colour = v.colour;
    o.local = v.local;
    o.rest = v.position;
    o.instance = 0;
    return o;
}

/// @hidden
public ItemInput input(ItemVaryings v)
{
    ItemInput i;
    i.uv = v.uv;
    i.vertexColour = v.colour;
    i.colour = sampleItem(v.uv) * v.colour;
    i.local = v.local;
    i.pixel = unviewed(v.position.xy);
    i.depth = 0.0;
    i.world = float3(0.0);
    i.normal = float3(0.0);
    i.screenUv = v.position.xy / frame.screen;
    i.time = frame.time;
    time = frame.time;
    beat = frame.beat;
    unit = max(frame.unit, 1e-4);
    i.unit = unit;
    i.canvas = canvasOf(v);
    i.rest = restCanvasOf(v, i.canvas);
    // Painted on the bent mesh: centred runs with uv over every triangle, measured in the
    // quad's own size (rest's, the same everywhere). Each triangle's own stretch would
    // give each its own size and cut shapes at the edges. Without a deform they agree.
    i.canvas.size = i.rest.size;
    i.canvas.centred = (v.uv - 0.5) * i.rest.size;
    shading = i;
    return i;
}

/// A pixel pass thread's input: its pixel on the quad the host hands over (no derivatives in
/// compute), the item's colour as white, and `local` as uv across the quad's size.
/// @hidden
public ItemInput tracedInput(float2 pixel, float2 corner, float2 xAxis, float2 yAxis)
{
    Canvas at = canvasFrom(xAxis, yAxis, corner, float2(0.0));
    float2 uv = at.uvAt(pixel);
    ItemInput i;
    i.uv = uv;
    i.vertexColour = float4(1.0);
    i.colour = float4(1.0);
    i.local = uv * at.size;
    i.pixel = pixel;
    i.depth = 0.0;
    i.world = float3(0.0);
    i.normal = float3(0.0);
    i.screenUv = pixel / frame.screen;
    i.time = time;
    i.unit = unit;
    i.canvas = canvasFrom(xAxis, yAxis, corner, uv);
    i.rest = i.canvas;
    shading = i;
    return i;
}

/// The item's texture at any UV: Godot's TEXTURE.
public float4 sampleItem(float2 uv)
{
    float4 texel = itemTexture.Sample(uv);
    if (frame.itemPremultiplied > 0.5 && texel.a > 0.0)
        texel.rgb /= texel.a;
    return texel;
}

/// What has been drawn on the target so far, at a screen UV (ItemInput.screenUv):
/// Godot's SCREEN_TEXTURE. The host refreshes the copy before any draw that reads
/// it if anything was drawn since the last copy. `lod` reads a blurrier mip.
public float4 sampleScreen(float2 uv, float lod = 0.0)
{
    return screenTexture.SampleLevel(uv, lod);
}

/// The frame's depth at a screen UV (ItemInput.screenUv): where the nearest
/// opaque thing drawn there sits in the draw order, 0 nearest to 1 (nothing).
/// Things drawn later are nearer. Every `shade` and every `deform` can read it.
/// The host fills it before any draw that reads it.
public float sampleDepth(float2 uv)
{
    return depthTexture.SampleLevel(uv, 0.0).r;
}

// ---- Global bindless textures & storage images (descriptor set 4, Vulkan descriptor indexing) ----

/// @hidden
[[vk::binding(0, 4)]] public Texture2D xanaduBindless2D[];
/// @hidden
[[vk::binding(1, 4)]] public SamplerState xanaduBindlessSamplers[8];
/// @hidden
[[vk::binding(2, 4)]] public RWTexture2D<float4> xanaduBindlessStorage[];

/// Static sampler indices in the global bindless sampler table (set 4, binding 1).
public static const uint SamplerLinearClamp = 0;
public static const uint SamplerLinearRepeat = 1;
public static const uint SamplerPointClamp = 2;
public static const uint SamplerPointRepeat = 3;
public static const uint SamplerAnisoClamp = 4;
public static const uint SamplerAnisoRepeat = 5;

/// Plain 32-bit handle into the global bindless texture table (0 = none/invalid).
/// Storable in any ECS component, uniform, or material struct.
public struct TextureHandle
{
    public uint index;
    public property bool valid => index != 0;
};

/// @hidden
public TextureHandle xanaduBindlessHandle(uint index)
{
    TextureHandle h;
    h.index = index;
    return h;
}

/// Samples a 2D texture from the global bindless table at `uv` with explicit `lod` (works in compute, task, mesh, vertex, and fragment stages).
public float4 sampleBindlessLevel(TextureHandle tex, float2 uv, float lod = 0.0, uint sampler = SamplerLinearClamp)
{
    if (tex.index == 0)
        return float4(0.0);
    return xanaduBindless2D[NonUniformResourceIndex(tex.index)].SampleLevel(
        xanaduBindlessSamplers[NonUniformResourceIndex(sampler)], uv, lod);
}

/// Samples a 2D texture from the global bindless table at `uv` using hardware derivatives (fragment stages; falls back to lod 0 in compute via sampleBindlessLevel).
public float4 sampleBindless(TextureHandle tex, float2 uv, uint sampler = SamplerLinearClamp)
{
    if (tex.index == 0)
        return float4(0.0);
    return xanaduBindless2D[NonUniformResourceIndex(tex.index)].Sample(
        xanaduBindlessSamplers[NonUniformResourceIndex(sampler)], uv);
}

/// Reads a texel from a 2D storage image in the global bindless storage table (set 4, binding 2).
public float4 loadBindless(TextureHandle tex, uint2 pixel)
{
    if (tex.index == 0)
        return float4(0.0);
    return xanaduBindlessStorage[NonUniformResourceIndex(tex.index)][pixel];
}

/// Writes a texel to a 2D storage image in the global bindless storage table (set 4, binding 2).
public void storeBindless(TextureHandle tex, uint2 pixel, float4 value)
{
    if (tex.index == 0)
        return;
    xanaduBindlessStorage[NonUniformResourceIndex(tex.index)][pixel] = value;
}
