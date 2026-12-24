using Friflo.Engine.ECS;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// On the tool's <see cref="ShaderSession"/>: the code and preview of one stack, its <see cref="Xanadu.Core.Subject"/>.
/// It outlives the stacks it shows: opening another builds a fresh editor on the same entity, and its tags (what the
/// preview overlays, whether the graph shows) carry over.
/// </summary>
internal struct ToolSession : ITag;

/// <summary>The editor's version when its files were last compared with the folder's; -1 to compare again.</summary>
internal struct ComparedVersion(int value) : IComponent
{
    public int Value = value;
}

/// <summary>The session shows the stack's render graph in place of its code.</summary>
internal struct GraphShown : ITag;

/// <summary>The preview draws the triangles' edges.</summary>
internal struct TrianglesShown : ITag;

/// <summary>The preview marks where uv is 0 and 1.</summary>
internal struct UvShown : ITag;

/// <summary>The preview renders at the game's full 1920x1080, shown scaled into its area (none of these: the area's own pixels).</summary>
internal struct SizeFull : ITag;

/// <summary>The preview renders at half the game's size, 960x540.</summary>
internal struct SizeHalf : ITag;

/// <summary>The preview renders at a quarter of the game's size, 480x270.</summary>
internal struct SizeQuarter : ITag;

/// <summary>Scenes edited in the UI section aren't in the code yet (<see cref="DesignSystem"/>): the stack is unsaved whatever its texts are.</summary>
internal struct EditsWaiting : ITag;

/// <summary>Save the session's stack, with what is still to be written into its code (<see cref="EditsWaiting"/>).</summary>
internal readonly record struct SaveStack;

/// <summary>Write the session's files to its folder, as they are.</summary>
internal readonly record struct WriteStack;

/// <summary>The files are read from the disk over what is unsaved: what waits (<see cref="EditsWaiting"/>) is not to be written.</summary>
internal readonly record struct DropEdits;

/// <summary>The session's files are about to be read or left: what waits is put into them before this returns.</summary>
internal readonly record struct SettleFiles;

/// <summary>Put the session's stack back as its folder holds it: a fresh editor on the folder's files.</summary>
internal readonly record struct RevertStack;

/// <summary>Open the search over stacks, files, names and actions.</summary>
internal readonly record struct SearchEverywhere;

/// <summary>Open the look's window, or put it away.</summary>
internal readonly record struct ToggleLook;
