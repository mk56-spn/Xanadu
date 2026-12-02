// xanadu.attributes: the marks written on a stack's uniforms and functions ([Default], [Fit],
// [Options], [Colour], [Global], [Grid], [Translucent], [CoversBox]). The compiler reads what they say;
// these declarations let Slang accept them and the editor hint them. xanadu.stage re-exports it.
module attributes;

/// A field's value when the material doesn't set one: up to four numbers.
[__AttributeUsage(_AttributeTargets.Var)]
public struct DefaultAttribute
{
    float x;
    float y = 0;
    float z = 0;
    float w = 0;
};

/// Asks for a value the item's shape gives when the item fits its shader to
/// it (FIT, on in the XIF editor): x and y become the shape's half width and
/// half height, in item units; z and w keep the set value.
///
///     [Fit] [Default(1, 1)] uniform float2 box;
[__AttributeUsage(_AttributeTargets.Var)]
public struct FitAttribute
{
};

/// Names a whole-number value's choices, split by |, so editors show a list of
/// names to pick from instead of a number: the first name is 0, the next 1, …
///
///     [Options("circle|box|star")] [Default(1)] uniform float shape;
[__AttributeUsage(_AttributeTargets.Var)]
public struct OptionsAttribute
{
    string names;
};

/// Shows a float3 or float4 value as a colour, with the colour picker, in every editor. A `uniform colour` is one
/// without saying so.
///
///     [Colour] [Default(1, 0.5, 0)] uniform float3 rim;
[__AttributeUsage(_AttributeTargets.Var)]
public struct ColourAttribute
{
};

/// Marks a read-only global every shader can read (Docs/shader-pipeline.md §0):
///
///     [Global] public StructuredBuffer<PlayFrame> playFrame;
///
/// in any library module. The API gives it its binding in every stage; whoever
/// owns the data declares it on the C# side (ShaderGlobals.Declare) under the
/// same name and writes it. The API itself knows nothing about what it holds.
/// An effect that reads a global the running host doesn't declare doesn't compile.
[__AttributeUsage(_AttributeTargets.Var)]
public struct GlobalAttribute
{
};

/// Put on `deform`: every rect the effect draws is cut into `columns` × `rows` cells
/// (uv 0..1 across, corners shared), so a deform has corners inside to bend, not just
/// four at its edges (a flag's wave, a page's curl); the host caps each side at 256.
///
///     [Grid(64, 36)] ItemVertex deform(ItemVertex v) { v.wave(12, 200, time); return v; }
[__AttributeUsage(_AttributeTargets.Function)]
public struct GridAttribute
{
    int columns;
    int rows;
};

/// Put on `deform`: its triangles test the depth but never write it (a graph's draw does this when
/// it has a blend:), so see-through ones
/// (glows, sparks) blend over each other instead of cutting holes in what lies behind.
/// They still hide behind what is nearer (a trace's surface, the effect's opaque triangles).
///
///     [Translucent] ItemVertex deform(ItemVertex v) { ... }
[__AttributeUsage(_AttributeTargets.Function)]
public struct TranslucentAttribute
{
};

/// Put before a graph's [Draw]: its grid covers the item's box on the target (the upright
/// rectangle round it, where its images sit) instead of its quad, so a turned item's images
/// show whole. Its deform and shade then see the box as the item: `canvas.size` is the box's.
/// What `present(colour, depth)` is lowered to.
///
///     [CoversBox] [Draw(shade: look)] ItemVertex shown(ItemVertex v) => v;
[__AttributeUsage(_AttributeTargets.Function)]
public struct CoversBoxAttribute
{
};

/// Put on `shade` or `graph`: declares the stack's target pixel size (`width` × `height`, or one
/// number for a square). The Shader IDE previews the stack at that exact resolution and aspect
/// ratio (fitted inside the preview box), and offscreen hosts adopt the declared size.
///
///     [Target(64)] float4 shade(ItemInput i) { ... }
///     [Target(256, 64)] float4 shade(ItemInput i) { ... }
[__AttributeUsage(_AttributeTargets.Function)]
public struct TargetAttribute
{
    int width;
    int height = 0;
};

/// Loads an image file into the global bindless texture table (set 4) and fills this `TextureHandle` uniform with its slot.
///
///     [Asset("Assets/Textures/icon.png")] uniform TextureHandle icon;
[__AttributeUsage(_AttributeTargets.Var)]
public struct AssetAttribute
{
    string path;
};
