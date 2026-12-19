using Friflo.Engine.ECS;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// One open shader editor: its code and preview of one stack (Docs/shader-ide-ecs.md). The shader tool has one;
/// each docs slot (<see cref="Xanadu.Slang.ShaderEditorSlot"/>) is one. The host runs and renders every session that
/// isn't hidden or <see cref="Covered"/> (<see cref="SessionRunSystem"/>, <see cref="ShaderSessions.Render"/>).
/// </summary>
internal struct ShaderSession : ITag;

/// <summary>
/// The editor built for the session's stack, the preview it made, and the canvas item both draw under.
/// One object for now (Docs/shader-ide-ecs.md, phase 2 splits it into the session's own components).
/// </summary>
internal struct SessionEditor : IComponent
{
    public ShaderCodeEditor? Code;
    public EffectPreview? Effect;
    public Handle Item;

    /// <summary>The canvas item the code's boxes (completion, hover) draw under, over the IDE's world; none where no world draws the code.</summary>
    public Handle? Boxes;
}

/// <summary>Something is over the session (the docs over the tool): it rests, neither run nor rendered.</summary>
internal struct Covered : ITag;
