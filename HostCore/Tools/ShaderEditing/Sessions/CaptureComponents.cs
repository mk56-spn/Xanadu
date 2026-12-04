using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// A PNG of the session's preview is wanted (<see cref="ShotSystem"/>): at the square's size, or
/// <see cref="PreviewShot.LargeWidth"/> wide when <see cref="Large"/>; written to <see cref="Path"/>, or with none
/// into <c>user://shader-shots</c>.
/// </summary>
internal struct ShotAsked(bool large, string? path = null) : IComponent
{
    public bool Large = large;
    public string? Path = path;
}

/// <summary>The session's PNG under way, from the frame its picture was picked until it is written.</summary>
internal struct ShotTaken(PreviewShot shot) : IComponent
{
    public PreviewShot Shot = shot;
}

/// <summary>The preview runs the stack as last saved beside the edited one (<see cref="CompareSystem"/>).</summary>
internal struct CompareShown : ITag;

/// <summary>With <see cref="CompareShown"/>: the saved stack on the right of the divider, the edited one on the left.</summary>
internal struct CompareSwapped : ITag;

/// <summary>The stack's files as last saved, which a compare runs beside the edits; its owner sets them.</summary>
internal struct SavedStack(List<StackFile> files) : IComponent
{
    public List<StackFile> Files = files;
}

/// <summary>The second preview a compare runs, while <see cref="CompareShown"/>.</summary>
internal struct ComparePreview(PreviewCompare value) : IComponent
{
    public PreviewCompare Value = value;
}
