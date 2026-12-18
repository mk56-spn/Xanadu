using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Rendering;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The preview the session's editor made: its live material (the GPU's reports), its run control, its target.</summary>
internal struct ShaderPreview(IEditorPreview view) : IComponent
{
    public IEditorPreview View = view;
}

/// <summary>The session's last good compile: the stack, its graph as the renderer runs it, its <c>print</c> calls; all null or empty before one.</summary>
internal struct LastBuild() : IComponent
{
    public CompiledShader? Stack;

    /// <summary>The plan, for a Spine stack; it has no <see cref="Stack"/>.</summary>
    public Xanadu.Slang.Spine.SpinePlan? World;
    public StackGraph? Shape;
    public IReadOnlyList<DebugSite> Sites = [];
}

/// <summary>The last good compile's passes and resources as entities, and which one is selected (<see cref="StackPlan"/>).</summary>
internal struct SessionPlan(StackPlan plan) : IComponent
{
    public StackPlan Plan = plan;
}

/// <summary>The fixtures the session's stack runs from.</summary>
internal struct Fixtures(StackFixtures value) : IComponent
{
    public StackFixtures Value = value;
}

/// <summary>The GRAPH board: the plan as boxes, sharing its selection.</summary>
internal struct GraphBoard(StackGraphView value) : IComponent
{
    public StackGraphView Value = value;
}

/// <summary>The values tuned under the preview, which the stack's schedule reads.</summary>
internal struct TunedValues(EditorTuning value) : IComponent
{
    public EditorTuning Value = value;
}

/// <summary>The top declaration the caret is in, in the stack's file with the keys; null outside one. The editor writes it each frame.</summary>
internal struct CaretOn : IComponent
{
    public string? Declaration;
}

/// <summary>The stack's files as the explorer and the file strip show them (role, problem counts), and the one in the first tab; written each frame.</summary>
internal struct StackFilesShown() : IComponent
{
    public IReadOnlyList<FileLook> Looks = [];
    public string? Open;
}

/// <summary>The library's names as completion, hovers, the handles and the search read them; made again when a module is saved.</summary>
internal struct LibraryNames(EditorLibrary value) : IComponent
{
    public EditorLibrary Value = value;
}
