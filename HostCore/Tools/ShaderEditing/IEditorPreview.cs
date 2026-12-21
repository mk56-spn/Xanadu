using System.Collections.Generic;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What a compile hands back: whatever the preview needs to show it, the values it can tune, and the
/// compiled stack its render graph is read from (null when the preview has none); the stack's fixtures and the one it
/// runs from (<see cref="FixtureNodes"/>).
/// </summary>
internal sealed record PreviewBuild(object Result, ShaderParam[] Params, CompiledShader? Stack = null, string[]? Fixtures = null, string? Fixture = null)
{
    /// <summary>What the compiler warned about, each on its file and line.</summary>
    public System.Collections.Generic.IReadOnlyList<XSlang.XsError> Warnings { get; init; } = [];
}

/// <summary>
/// What the shader editor turns its code into and draws on the right. The editor
/// owns the text, the problems, completion and the layout; a preview owns the
/// compile and the picture: the shader tool's is a whole stack.
/// </summary>
internal interface IEditorPreview : IDisposable
{
    /// <summary>The name Slang's errors carry for the code's own lines.</summary>
    string Label { get; }

    /// <summary>Values the code may use without declaring them, for completion and hovering.</summary>
    IEnumerable<(string Name, string Type, string? Note)> Provided { get; }

    /// <summary>Two lines under the problems: what the code is, and what it may use undeclared.</summary>
    string[] Help { get; }

    /// <summary>Slang the code can lean on that isn't in the library (types the preview declares), for completion.</summary>
    string Prelude => "";

    /// <summary>Type names <see cref="Prelude"/> declares, so the lint knows them.</summary>
    IEnumerable<string> Types => [];

    /// <summary>Off the frame: compiles the code, or throws with Slang's message.</summary>
    PreviewBuild Compile(string source);

    /// <summary>On the frame: shows what <see cref="Compile"/> made. Returns what to add to the status (" · lab sets time").</summary>
    string Show(PreviewBuild build);

    /// <summary>Where the picture goes; called at first and when the divider moves.</summary>
    void Place(Rect2 area);

    /// <summary>Every frame: the pointer (on the preview, or where it last was) and the sliders' values.</summary>
    void Update(Vector2 pointer, EditorTuning tuning);

    /// <summary>
    /// Every frame after <see cref="Update"/>: the player's input for a world on the preview (<c>engine.input</c>), the
    /// keys while the preview has them, the buttons while the pointer is over it.
    /// </summary>
    void Play(MoonWorks.Input.Inputs inputs, bool keys, bool buttons);

    /// <summary>
    /// Whether the shader reads the clock the editor's clip timeline hands it
    /// (<see cref="UseClock"/>), so scrubbing the timeline moves it. A preview
    /// that keeps the host's time shows the timeline following that time instead.
    /// </summary>
    bool TakesClock => false;

    /// <summary>Every frame before <see cref="Update"/>: the time the shader should see, in seconds and song beats.</summary>
    void UseClock(float seconds, float beats) { }

    /// <summary>
    /// Every frame: a value the IDE's instrumenting reads (<c>Slang.ProbeNodes.Window</c>, <c>Slang.ShapeSites.Canvas</c>).
    /// A preview that instruments declares it in what it compiles and sets it on its material.
    /// </summary>
    void UseProbe(string uniform, Vector4 value) { }

    /// <summary>
    /// What stops the shown code running, found while it runs rather than when it compiled (a graph whose values make
    /// it impossible); null when nothing does. Read every frame, listed with the problems.
    /// </summary>
    string? Problem => null;

    /// <summary>Whether the code runs, paused and stepped; null for a preview that always runs.</summary>
    IPreviewRun? Run => null;

    /// <summary>Once a frame, before it draws: the run goes on by <paramref name="delta"/> seconds, if it runs.</summary>
    void Tick(float delta) { }

    /// <summary>Drops what the code keeps from frame to frame, as a new compile does, without compiling.</summary>
    void Reset() { }

    /// <summary>The preview's own GPU passes, before the canvas draws.</summary>
    void Render(MoonWorks.Graphics.CommandBuffer commands) { }

    /// <summary>The material currently shown, for reading <c>[Reported]</c> buffers and setting watch windows.</summary>
    Xanadu.Ui.Systems.Canvas.CanvasMaterial? Material => null;

    /// <summary>Sets the buffer and image names whose watch copy passes are compiled into the stack.</summary>
    void UseWatches(string[] buffers, string? image) { }

    /// <summary>
    /// Every frame: the preview's camera (<c>Slang.PreviewCamera</c>) as (offset x, offset y, zoom, 0), a point drawn
    /// at p showing at p * zoom + offset. A preview that takes it declares it in what it compiles.
    /// </summary>
    void UseCamera(Vector4 camera) { }

    /// <summary>The stack's own <c>[Target(w, h)]</c> it draws at, fitted into the square; null when it draws on the square itself.</summary>
    (int Width, int Height)? Target => null;

    /// <summary>Picks the fixture the next compile runs from: "" for none, else that one, or the stack's first when it has no such one.</summary>
    void UseFixture(string? name) { }
}
