using System.Collections.Generic;
using Xanadu.Core.Rendering;
using Xanadu.GpuBridge;
using Matrix4x4 = System.Numerics.Matrix4x4;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>
/// One value a material's shader reads, as the host's compiler reports it:
/// its name, how many channels (a matrix's columns), whether it is an integer,
/// and its default. A matrix has more than one of <paramref name="Rows"/> and
/// is kept with <see cref="CanvasMaterial.Set(string, Matrix4x4)"/>.
/// </summary>
public readonly record struct MaterialParam(
    string Name, int Channels, bool IsInt, Vector4 Default, bool IsBool = false, bool IsUnsigned = false, int Rows = 1,
    bool Fit = false, IReadOnlyList<string>? Options = null, bool Colour = false)
{
    public bool IsMatrix => Rows > 1;
}

/// <summary>
/// A canvas subtree a material's graph sees as a <c>[View] Image&lt;float4&gt;</c>: <paramref name="Root"/> drawn again before the
/// frame, placed as the tree places it, then by <paramref name="Transform"/> on the screen (a zoom, an offset, a flip).
/// </summary>
public readonly record struct MaterialView(Handle Root, Transform2D Transform);

/// <summary>What a material draws in place of its effect's shade (<see cref="CanvasMaterial.Overlay"/>).</summary>
public enum MaterialOverlay
{
    /// <summary>The effect itself.</summary>
    None,

    /// <summary>Every triangle's edges, line-filled after the vertex stage.</summary>
    Triangles,

    /// <summary>Lines where uv is 0 and 1 on both axes, from the uv the vertex stage hands on.</summary>
    UvLines,
}

/// <summary>A material's own clock: the time its graph and shade see, and the step its graph's passes take this frame.</summary>
public readonly record struct MaterialClock(float Time, float Dt);

/// <summary>
/// What a canvas item draws with when it isn't the plain canvas shader: a
/// shader (a Slang effect by its path in the game folder, Docs/host.md §5.5),
/// a blend mode, and named values and textures the shader reads. Engine-free,
/// so scenes build and tune materials without Godot; the host compiles the
/// shader and packs the values by name (fields of its <c>Params</c> block).
/// </summary>
/// <remarks>
/// Values are kept as <see cref="Vector4"/>; a float uses X, a colour XYZW as
/// RGBA. Matrices are kept apart, as <see cref="Matrix4x4"/> read by row and
/// column (<c>m[row, column]</c>), the unused corner ignored. A value the
/// material doesn't set keeps the shader's own default; an unset matrix is
/// the identity.
/// </remarks>
public sealed class CanvasMaterial(string shader, BlendMode blend = BlendMode.Mix, string? instance = null)
{
    /// <summary>
    /// The run value the host hands every shader as <c>unit</c> (screen pixels per item unit), not a uniform: its name
    /// can't be one, so no shader's value meets it.
    /// </summary>
    public const string Unit = "xanadu.unit";

    private readonly Dictionary<string, Vector4> _values = [];
    private readonly Dictionary<string, int> _integers = [];
    private readonly Dictionary<string, Handle> _textures = [];
    private readonly Dictionary<string, Matrix4x4> _matrices = [];
    private readonly Dictionary<string, MaterialView> _views = [];

    /// <summary>
    /// The effect's path, such as <c>Assets/Shaders/Game/note_background</c>;
    /// empty for the plain canvas shader. For an effect made from <see cref="Source"/>,
    /// the name it is cached and reported by.
    /// </summary>
    public string Shader { get; } = shader;

    /// <summary>
    /// A level shader's own code (an effect body: uniforms and
    /// <c>float4 shade(Canvas canvas)</c>), which the host wraps into an entry
    /// point; null for a shipped effect at <see cref="Shader"/>.
    /// </summary>
    public string? Source { get; private init; }

    /// <summary>A material for a level shader's code; <paramref name="name"/> names it in errors and caches.</summary>
    /// <param name="overlay">Draws one of the shader editor's overlays instead of the code's shade (see <see cref="Overlay"/>).</param>
    public static CanvasMaterial FromSource(
        string name, string source, BlendMode blend = BlendMode.Mix, MaterialOverlay overlay = MaterialOverlay.None, CustomBlend? custom = null) =>
        new(name, blend) { Source = source, Overlay = overlay, Custom = custom };

    /// <summary>
    /// Draws a look of the shader editor's instead of the effect's own shade, through
    /// the effect's own vertex stage (its <c>deform</c>), so it shows where the
    /// triangles and the uv really land; values still feed the vertex stage.
    /// </summary>
    public MaterialOverlay Overlay { get; private init; }

    public BlendMode Blend { get; } = blend;

    /// <summary>
    /// The clock its graph and shade run on, in place of the frame's; null for the frame's. The shader IDE's run control
    /// sets it, so a paused stack's time holds and a step moves it one fixed frame.
    /// </summary>
    public MaterialClock? Clock { get; set; }

    /// <summary>
    /// The last node of its graph's plan to run this frame, by its place in the plan; null to run it whole. The shader
    /// IDE's run to pass sets it for one frame: the stack's own nodes after it don't run, generated ones still report.
    /// </summary>
    public int? Cut { get; set; }

    /// <summary>
    /// The full fixed-function blend, overriding <see cref="Blend"/> when set
    /// (Labs' blend lab). Fixed for the material's life: make a new material to change it.
    /// </summary>
    public CustomBlend? Custom { get; init; }

    /// <summary>A name for this use of the shader (such as "background"), so the tuner can tell uses apart.</summary>
    public string? Instance { get; } = instance;

    /// <summary>Goes up whenever a value or texture changes.</summary>
    public int Version { get; private set; }

    public IReadOnlyDictionary<string, Vector4> Values => _values;

    /// <summary>
    /// Whole-number values by name, kept exact: a <c>uint</c> or <c>int</c> uniform gets these bits as they are. Through
    /// <see cref="Values"/> (floats) a number past 2^24 would round, so a mask or count that large comes out wrong.
    /// </summary>
    public IReadOnlyDictionary<string, int> Integers => _integers;

    /// <summary>The matrix values by name, read <c>m[row, column]</c>.</summary>
    public IReadOnlyDictionary<string, Matrix4x4> Matrices => _matrices;

    public void Set(string name, Matrix4x4 value)
    {
        if (_matrices.TryGetValue(name, out Matrix4x4 old) && old == value)
            return;

        _matrices[name] = value;
        Version++;
    }

    /// <summary>Textures by the name of the sampler that reads them; ids from the canvas server.</summary>
    public IReadOnlyDictionary<string, Handle> Textures => _textures;

    public void Set(string name, Vector4 value)
    {
        if (_values.TryGetValue(name, out Vector4 old) && old == value)
            return;

        _values[name] = value;
        _integers.Remove(name);
        Version++;
    }

    public void Set(string name, float value) => Set(name, new Vector4(value, 0, 0, 0));

    /// <summary>A whole number, exact (<see cref="Integers"/>).</summary>
    public void Set(string name, int value)
    {
        if (_integers.TryGetValue(name, out int old) && old == value)
            return;

        _integers[name] = value;
        _values.Remove(name);
        Version++;
    }

    /// <summary>A whole number, exact, its bits as they are (a mask, a frame count).</summary>
    public void Set(string name, uint value) => Set(name, unchecked((int)value));

    public void Set(string name, Vector2 value) => Set(name, new Vector4(value.X, value.Y, 0, 0));

    public void Set(string name, Vector3 value) => Set(name, new Vector4(value.X, value.Y, value.Z, 0));

    public void Set(string name, Color value) => Set(name, new Vector4(value.R, value.G, value.B, value.A));

    public void SetTexture(string name, Handle texture)
    {
        if (_textures.TryGetValue(name, out Handle old) && old == texture)
            return;

        _textures[name] = texture;
        Version++;
    }

    /// <summary>
    /// What the host hands the stack's lists: <c>[Host]</c> data, set whole or written in ranges, and the lengths of the
    /// lists it sizes at run time (<see cref="HostLists"/>).
    /// </summary>
    public HostLists Lists { get; } = new();

    /// <summary>
    /// The OUT side of this material: what the graph's <c>[Reported]</c> lists and stored values last held, read back
    /// asynchronously by the host a few frames after the GPU wrote them.
    /// </summary>
    public MaterialReports Reports { get; } = new();

    /// <summary>
    /// The subtrees the graph's <c>[View]</c> images show, by the image's name. A view nothing names here is clear; an
    /// item showing this material isn't drawn into its own views.
    /// </summary>
    public IReadOnlyDictionary<string, MaterialView> Views => _views;

    /// <summary>Names the subtree under <paramref name="root"/> as the graph's <c>[View]</c> image <paramref name="name"/>, placed on screen by <paramref name="transform"/>.</summary>
    public void SetView(string name, Handle root, Transform2D transform) => _views[name] = new MaterialView(root, transform);

    public void ClearView(string name) => _views.Remove(name);

    /// <summary>The value set under <paramref name="name"/>, or <paramref name="fallback"/>.</summary>
    public Vector4 Get(string name, Vector4 fallback = default) => TryGet(name, out Vector4 value) ? value : fallback;

    /// <summary>The value set under <paramref name="name"/>, a whole number as its first channel; false when none is.</summary>
    public bool TryGet(string name, out Vector4 value)
    {
        if (_values.TryGetValue(name, out value))
            return true;
        bool whole = _integers.TryGetValue(name, out int number);
        value = new Vector4(number, 0, 0, 0);
        return whole;
    }

    public float GetFloat(string name, float fallback = 0f) => Get(name, new Vector4(fallback, 0, 0, 0)).X;

    /// <summary>Optional mirrored GPU Material entity id for <c>MaterialRef</c> sharing on the Spine (Docs/xslang/spine.md §8.3).</summary>
    public uint? MaterialEntityId { get; set; }

    /// <summary>Stages this material's scalar values, matrices, host lists, and bindless texture indices onto <paramref name="bridge"/>.</summary>
    public void SyncTo(IGpuBridge bridge)
    {
        foreach ((string name, Vector4 v) in _values)
            bridge.SetScalar(name, in v);
        foreach ((string name, int n) in _integers)
            bridge.SetScalar(name, in n);
        foreach ((string name, Matrix4x4 m) in _matrices)
            bridge.SetScalar(name, in m);
        foreach ((string name, _) in _textures)
        {
            uint idx = bridge.TextureIndex(name);
            if (idx != 0u)
                bridge.SetScalar(name, in idx);
        }
        Lists.SyncTo(bridge);
    }

    /// <summary>Projects this material's offscreen <see cref="Views"/> into Spine Surface entity links (<c>Target</c>/<c>Reads</c>).</summary>
    public void CollectSurfaceViews(List<SpineSurfaceView> dst, uint firstSurfaceId = 1u)
    {
        uint surfId = firstSurfaceId;
        foreach ((string name, MaterialView view) in _views)
            dst.Add(new SpineSurfaceView(name, view.Root, view.Transform, surfId++));
    }
}
