using System.Collections.Generic;
using System.Linq;
using Xanadu.Rendering;
using Xanadu.Host.Tools;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A shipped shader stack on a 16:9 quad, compiled from the bricks being edited
/// (composed by the editor), not the folder, through the same wrapper as level
/// shaders (its <c>shade</c> takes <c>Canvas</c> and/or <c>ItemInput</c>; a
/// <c>deform</c> bends the quad, drawn as a grid so it has corners to move). A
/// stack with a pool draws the quad once per item, a plain rect each, placed by
/// its deform brick; the overlays are off for it. Textures it declares
/// past the item's own draw white until the tool can feed them. Behind it the
/// backdrop effect (<see cref="Backdrop"/>) fills the same quad, so
/// an effect that reads the screen shows what it does to something. Over it,
/// on request, the triangles and where uv is 0 and 1 (<see cref="ShowOverlays"/>),
/// both drawn through the effect's own vertex stage. With <see cref="Beside"/>, a second stack is drawn after it
/// over the same quad, as it is on disk: two materials in one frame, for graphs that share resources. A stack's
/// <see cref="Text"/> draws a line of glyphs in place of the quad. <see cref="Post"/> adds a stack to the renderer's post list. A stack's <c>[View]</c> images show the backdrop's subtree mirrored top to bottom (<see cref="Mirror"/>).
/// The backdrop's subtree is what <see cref="Run"/> pauses: lifted offscreen, its last frame held in the square.
/// </summary>
internal sealed class EffectPreview : IEditorPreview
{
    /// <summary>The effect drawn behind every preview, so ones that read what is behind them (frosted glass) have something to show.</summary>
    public const string Backdrop = "Assets/Shaders/Misc/ShaderBackground";

    private readonly CanvasRenderer _renderer;
    private readonly CanvasPipelines _pipelines;
    private readonly Handle _backdrop;
    private readonly PreviewRun _run;
    private readonly Handle _item;
    private readonly string _label;
    private CanvasMaterial? _material;

    /// <summary>A stack (its name or path) drawn after the open one over the same quad, from its folder; null for none.</summary>
    public static string? Beside { get; set; }

    /// <summary>A line the open stack draws instead of its quad: shaped glyphs, one quad each; null draws the quad.</summary>
    public static string? Text { get; set; }

    /// <summary>A stack (its name or path) the renderer draws over the whole window after the tree, as a post material; null for none.</summary>
    public static string? Post { get; set; }

    private readonly CanvasMaterial? _post;

    /// <summary>The <see cref="Beside"/> stack's item and material; null without one.</summary>
    private readonly (Handle Item, CanvasMaterial Material)? _beside;

    /// <summary>A stack (its name or path) drawn before the open one over the same quad, so the open one sees it under it; null for none.</summary>
    public static string? Under { get; set; }

    /// <summary>The <see cref="Under"/> stack's item and material; null without one.</summary>
    private readonly (Handle Item, CanvasMaterial Material)? _under;

    /// <summary>The overlays, drawn over the effect: the triangles' edges, and the uv lines.</summary>
    private readonly Overlay _triangles, _uv;

    /// <summary>The code last shown, which the overlays draw through.</summary>
    private string? _source;
    private Rect2 _area;
    private (int Columns, int Rows)? _grid;

    /// <summary>
    /// Whether the code shown has a graph: one plain rect (its nodes need the quad uncut), no overlays.
    /// </summary>
    private bool _graph;

    /// <summary>Whether the code shown has a graph, which the overlays don't draw yet.</summary>
    public bool HasGraph => _graph;

    /// <summary>One overlay: its item and, while on, its material (the code with the overlay for shade).</summary>
    private sealed class Overlay(MaterialOverlay kind, Handle item)
    {
        public readonly MaterialOverlay Kind = kind;
        public readonly Handle Item = item;
        public bool On;
        public CanvasMaterial? Material;
    }

    /// <param name="host">Where the preview hangs: its backdrop is a child, the effect a child of that, so it draws over.</param>
    public EffectPreview(CanvasRenderer renderer, Handle host, string label)
    {
        _renderer = renderer;
        _pipelines = renderer.Pipelines;
        Handle item = _backdrop = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, host);
        _run = new PreviewRun(renderer, host, item, Reset);
        _label = label;
        // Made before the stack's item, so it draws under it.
        if (Under is { } under)
            _under = Companion(under, "--under", item);
        _item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(_item, item);
        // Nothing to show until a compile hands over a material: the bare quad would be a white box.
        CanvasServer.Current.SetVisible(_item, false);
        // Made after the effect's item, so they draw over it: triangles, then the uv lines on top.
        _triangles = new Overlay(MaterialOverlay.Triangles, CanvasServer.Current.CreateItem());
        _uv = new Overlay(MaterialOverlay.UvLines, CanvasServer.Current.CreateItem());
        CanvasServer.Current.SetParent(_triangles.Item, item);
        CanvasServer.Current.SetParent(_uv.Item, item);
        CanvasServer.Current.SetVisible(_triangles.Item, false);
        CanvasServer.Current.SetVisible(_uv.Item, false);
        CanvasServer.Current.SetMaterial(_backdrop, new CanvasMaterial(Backdrop));
        if (Beside is { } beside)
            _beside = Companion(beside, "--beside", item);

        if (Post is { } post)
        {
            _post = FromFolder(post, "--post");
            _renderer.AddPost(_post);
        }
    }

    /// <summary>Another stack from its folder, drawn under <paramref name="parent"/> as it is on disk, after what is there.</summary>
    private static (Handle Item, CanvasMaterial Material) Companion(string stack, string flag, Handle parent)
    {
        Handle made = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(made, parent);
        CanvasMaterial material = FromFolder(stack, flag);
        CanvasServer.Current.SetMaterial(made, material);
        return (made, material);
    }

    /// <summary>A stack as its folder has it, by its path or its name under <c>Assets/Shaders</c>.</summary>
    private static CanvasMaterial FromFolder(string stack, string flag)
    {
        string path = stack.StartsWith("Assets/", StringComparison.Ordinal) ? stack : "Assets/Shaders/" + stack;
        string folder = GamePaths.Full(path);
        if (!ShaderStack.IsStack(folder))
            throw new ArgumentException($"{flag}: no stack {stack} under Assets/Shaders");
        return CanvasMaterial.FromSource(path, ShaderStack.Compose(path, ShaderStack.Read(folder)));
    }

    public string Label => _label;

    public IEnumerable<(string Name, string Type, string? Note)> Provided => [];

    public string[] Help =>
    [
        "A stack is every .slang file in its folder, read as one: void graph() runs its passes and draws; shade alone draws the item.",
        "Entries: graph(), shade(ItemInput i, Canvas canvas), deform(v). GRAPH shows what runs.",
        "Ctrl+S saves every file to the folder. Picking another stack keeps these edits until the tool closes.",
    ];

    private string[] _watchBuffers = [];
    private string? _watchImage;

    public CanvasMaterial? Material => _material;

    public void UseWatches(string[] buffers, string? image) => (_watchBuffers, _watchImage) = (buffers, image);

    private string? _fixture;

    public void UseFixture(string? name) => _fixture = name;

    public PreviewBuild Compile(string source)
    {
        // Probed: its clips report themselves and its draws' motion is measured for the timeline (ProbeNodes), the
        // window set each frame. Watched resources get copy passes (WatchNodes). Code the probe can't run (a [Grid]
        // stack can't have a graph) shows unprobed.
        // The IDE's compile turns print on (DebugNodes): its calls report to OUTPUT here and compile away elsewhere.
        // A hosted stack runs from a fixture in place of its host (FixtureNodes): the one picked, else its first; "" none.
        // Seen through the preview's camera (PreviewCamera): pan and zoom on what lands on the frame.
        source = PreviewCamera.Ask(source);
        string[] fixtures = [.. FixtureNodes.Of(source).Select(fixture => fixture.Name)];
        string? fixture = _fixture == "" ? null : fixtures.Contains(_fixture) ? _fixture : fixtures.FirstOrDefault();
        if (fixture is not null)
            source = FixtureNodes.Ask(source, fixture);
        string watched = DebugNodes.Ask(_watchBuffers.Length > 0 || _watchImage is not null ? WatchNodes.Ask(source, _watchBuffers, _watchImage) : source);
        CompiledShader compiled;
        try
        {
            string instrumented = watched + $"\nuniform float4 {ProbeNodes.Window};\nuniform float4 {ShapeSites.Canvas};\n";
            compiled = SlangShaders.CompileEffectBody(Label, instrumented);
            source = instrumented;
        }
        catch (Exception)
        {
            compiled = SlangShaders.CompileEffectBody(Label, watched);
            source = watched;
        }

        PreviewBuild build = new(source, compiled.Params, compiled, fixtures, fixture);
        // Off the frame, so the overlays' first draw finds them in Slang's cache. Graphs have none (yet).
        if (Graphs(build))
            return build;
        if (_triangles.On)
            SlangShaders.CompileEffectBody(Label, source, SlangShaders.TrianglesOverlay);
        if (_uv.On)
            SlangShaders.CompileEffectBody(Label, source, SlangShaders.UvOverlay);
        return build;
    }

    /// <summary>Turns the overlays on and off: the triangles' edges, and lines where uv is 0 and 1.</summary>
    public void ShowOverlays(bool triangles, bool uv)
    {
        Turn(_triangles, triangles);
        Turn(_uv, uv);
    }

    private void Turn(Overlay overlay, bool on)
    {
        if (overlay.On == on)
            return;
        overlay.On = on;
        Refresh(overlay);
    }

    /// <summary>Gives an overlay a material for the code now shown, or none while it's off.</summary>
    private void Refresh(Overlay overlay)
    {
        CanvasMaterial? previous = overlay.Material;
        overlay.Material = overlay.On && !_graph && _source is { } source
            ? CanvasMaterial.FromSource(Label, source, overlay: overlay.Kind)
            : null;
        CanvasServer.Current.SetVisible(overlay.Item, overlay.Material is not null);
        if (overlay.Material is not null)
            CanvasServer.Current.SetMaterial(overlay.Item, overlay.Material);
        if (previous is not null)
            _pipelines.Forget(previous);
    }

    public string? Problem => _material is { } material && _renderer.GraphProblem(material) is { } problem ? $"graph() can't run: {problem}" : null;

    /// <summary>Whether the stack runs: pause, step and reset.</summary>
    public PreviewRun Run => _run;

    /// <summary>The build last shown, which a reset puts in again as a new material.</summary>
    private PreviewBuild? _shownBuild;

    /// <summary>Drops the stack's kept state (lists, histories, caches) by making its material again from the same code.</summary>
    public void Reset()
    {
        _run.Restart();
        if (_shownBuild is { } build)
            Show(build);
    }

    public string Show(PreviewBuild build)
    {
        _shownBuild = build;
        _run.Made();
        CanvasMaterial? previous = _material;
        _material = _run.Material = CanvasMaterial.FromSource(Label, (string)build.Result);
        _views = build.Stack?.Build?.Shape.Images.Where(image => image.View).Select(image => image.Name).ToArray() ?? [];
        Mirror();
        CanvasServer.Current.SetMaterial(_item, _material);
        CanvasServer.Current.SetVisible(_item, true);
        if (previous is not null)
            _pipelines.Forget(previous);
        _source = (string)build.Result;
        (int, int)? grid = DeformGrid.Of(_source);
        bool graph = Graphs(build);
        if (grid != _grid || graph != _graph)
        {
            (_grid, _graph) = (grid, graph);
            Place(_area);
        }

        Refresh(_triangles);
        Refresh(_uv);
        return "";
    }

    /// <summary>The open stack's <c>[View]</c> images, which the tool fills with the backdrop's subtree, mirrored.</summary>
    private string[] _views = [];

    /// <summary>
    /// Names every view of the open stack: the backdrop and what hangs under it (the beside stack, the overlays; the
    /// stack's own item is left out of its own view), flipped top to bottom about the preview's middle, as a reflection.
    /// </summary>
    private void Mirror()
    {
        if (_material is null)
            return;
        float middle = _area.Position.Y + _area.Size.Y / 2;
        var flipped = new Transform2D(1, 0, 0, -1, 0, 2 * middle);
        foreach (string view in _views)
            _material.SetView(view, _backdrop, flipped);
    }

    /// <summary>
    /// Whether the build runs a graph of its own. The IDE's lowerings (probes, prints, watches) give nearly every stack a
    /// <c>graph()</c> of generated <c>xanadu…</c> passes; those don't count, so a stack that only shades keeps its fine
    /// mesh and its TRIANGLES and UV overlays.
    /// </summary>
    private static bool Graphs(PreviewBuild build) =>
        build.Stack is { } stack
            ? stack.Build is { } plan && Array.Exists(plan.Passes, pass => !pass.Generated)
            : ShaderStack.RolesOf((string)build.Result).Contains(StackRole.Graph);

    /// <remarks>
    /// An effect with a <c>[Grid]</c> or a graph gets one plain rect, cut by the renderer as a level item's
    /// would be; without one, the preview's own fine grid, so any deform has corners to bend.
    /// </remarks>
    public void Place(Rect2 area)
    {
        _area = area;
        _run.Place(area);
        Mirror();
        // Everything over the backdrop stays on the preview: a deform or a graph's draws may land past it.
        CanvasServer.Current.SetCustomRect(_backdrop, true, area);
        CanvasServer.Current.SetClip(_backdrop, true);
        CanvasServer.Current.Clear(_backdrop);
        CanvasServer.Current.AddRect(_backdrop, area, Colors.White);
        foreach ((Handle Item, CanvasMaterial Material)? companion in (ReadOnlySpan<(Handle, CanvasMaterial)?>)[_beside, _under])
            if (companion is { } shown)
            {
                CanvasServer.Current.Clear(shown.Item);
                CanvasServer.Current.AddRect(shown.Item, area, Colors.White);
            }

        foreach (Handle item in (ReadOnlySpan<Handle>)[_item, _triangles.Item, _uv.Item])
        {
            CanvasServer.Current.Clear(item);
            if (Text is { } line)
                _text.DrawTextStyled(item, area, line, Colors.White, TextSize(area));
            else if (_grid is not null || _graph)
                CanvasServer.Current.AddRect(item, area, Colors.White);
            else
                PreviewMesh.Add(item, area, Colors.White);
        }
    }

    /// <summary>Draws <see cref="Text"/>: the host's canvas, which shapes it and places a quad per glyph.</summary>
    private readonly IRectCanvas _text = Xanadu.Ui.Systems.HostPlatform.NewCanvas();

    /// <summary>The line's font size: a third of the preview's height, at most what fits its width.</summary>
    private static int TextSize(Rect2 area) =>
        (int)Math.Clamp(Math.Min(area.Size.Y / 3, area.Size.X * 1.6f / Math.Max(1, Text!.Length)), 12, 160);

    /// <summary>What the instrumenting reads (the probes' window, the shape sites' canvas), set on the material each frame.</summary>
    private readonly Dictionary<string, Vector4> _probes = [];

    public void UseProbe(string uniform, Vector4 value) => _probes[uniform] = value;

    /// <summary>The camera, set on the material and the overlays each frame.</summary>
    private Vector4 _camera = new(0, 0, 1, 0);

    public void UseCamera(Vector4 camera)
    {
        if (camera != _camera)
            _run.Viewed();
        _camera = camera;
    }

    public void Update(Vector2 pointer, EditorTuning tuning)
    {
        if (_material is not null)
        {
            tuning.Apply(_material);
            foreach ((string uniform, Vector4 value) in _probes) _material.Set(uniform, value);
            _material.Set(PreviewCamera.Uniform, _camera);
        }

        // The overlays' deform reads the same values, so they land where the effect does.
        foreach (Overlay overlay in (ReadOnlySpan<Overlay>)[_triangles, _uv])
            if (overlay.Material is not null)
            {
                tuning.Apply(overlay.Material);
                overlay.Material.Set(PreviewCamera.Uniform, _camera);
            }
    }

    public void Dispose()
    {
        _run.Play();
        _run.Dispose();
        CanvasServer.Current.Free(_backdrop);
        if (_material is not null)
            _pipelines.Forget(_material);
        foreach (Overlay overlay in (ReadOnlySpan<Overlay>)[_triangles, _uv])
        {
            if (overlay.Material is not null)
                _pipelines.Forget(overlay.Material);
            CanvasServer.Current.Free(overlay.Item);
        }

        CanvasServer.Current.Free(_item);
        if (_post is not null)
        {
            _renderer.RemovePost(_post);
            _pipelines.Forget(_post);
        }

        foreach ((Handle Item, CanvasMaterial Material)? companion in (ReadOnlySpan<(Handle, CanvasMaterial)?>)[_beside, _under])
            if (companion is { } made)
            {
                _pipelines.Forget(made.Material);
                CanvasServer.Current.Free(made.Item);
            }
    }
}
