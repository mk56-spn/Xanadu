using Friflo.Engine.ECS;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

// A session's views of the code (Docs/shader-ide-ecs.md): each is its column node in the row of views, its Owner the
// session, Selected on the one that last had the keys (the one the files, the problems and the clips open texts in).
// Its tabs are buttons in its strip (EditorTabs).

/// <summary>A view of the code: the column holding its tabs, find bar and text editor.</summary>
internal struct CodeView : ITag;

/// <summary>The view's parts: its text editor and what follows it (popups, find bar, tabs; <see cref="EditorGroup"/>).</summary>
internal struct ViewParts(EditorGroup parts) : IComponent
{
    public EditorGroup Value = parts;
}

/// <summary>A tab: its button in a view's strip. Its Subject is the text, its FirstRow where that text was left scrolled.</summary>
internal struct EditorTab : ITag;

/// <summary>On the tab of the stack's file shown last in its view: the one the handles, the inspector and the lint follow.</summary>
internal struct LastFile : ITag;

/// <summary>
/// On the row of a session's views (its Owner the session): what a new view is made with: the canvas item its code
/// draws under, the library's names and colours, and whether views split (the tool's) or stay one (the docs').
/// </summary>
internal struct ViewRow(Handle parent, SlangHints hints, SlangColours colours, bool splits, bool world) : IComponent
{
    public Handle Parent = parent;
    public SlangHints Hints = hints;
    public SlangColours Colours = colours;
    public bool Splits = splits;

    /// <summary>The IDE's world draws the views' text.</summary>
    public bool World = world;
}
