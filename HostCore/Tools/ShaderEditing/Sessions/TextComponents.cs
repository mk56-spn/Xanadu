using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

// A session's texts (Docs/shader-ide-ecs.md): one entity each, its Owner the session, its Name the label its tab
// shows, read-only while it carries the UI's ReadOnly tag. Which kind of text it is, is its tag.

/// <summary>One of the stack's own files, by its <see cref="Xanadu.Core.Name"/>.</summary>
internal struct StackText : ITag;

/// <summary>A library module gone to: its <see cref="Xanadu.Core.FilePath"/> is the module's, its <see cref="SavedText"/> what the file holds.</summary>
internal struct LibraryText : ITag;

/// <summary>Text the IDE made (the stack's SPIR-V): always read-only, never saved, closed like a module's.</summary>
internal struct GeneratedText : ITag;

/// <summary>The text itself and its undo history.</summary>
internal struct TextDoc(TextBuffer buffer) : IComponent
{
    public TextBuffer Buffer = buffer;
    public TextHistory History = new(buffer);
}

/// <summary>A module's text as its file holds it; whether the buffer differs is worked out again only when it changes.</summary>
internal struct SavedText(string text) : IComponent
{
    public string Text = text;
    public int ReadVersion = -1;
    public bool Differs;
}

/// <summary>The first row shown: a tab keeps where its text was left scrolled while another is in the view.</summary>
internal struct FirstRow : IComponent
{
    public int Value;
}

/// <summary>
/// Every problem on a text's own lines: the GPU checks failing now (<see cref="Firing"/>), first as they are errors of
/// the running code, then the last compile's (<see cref="Compiled"/>), with its colour conversions. <see cref="All"/>
/// is made again when either changes, so a reader can tell it changed by reference.
/// </summary>
internal struct TextProblems() : IComponent
{
    public List<SlangProblem> All = [];
    public List<SlangProblem> Compiled = [];
    public List<SlangProblem> Firing = [];
    public List<(ColourConversion Place, string Text)> Conversions = [];
}

/// <summary>The live templates file (<see cref="CodeTemplates"/>): its <see cref="SavedText"/> is the file's, and Ctrl+S writes it.</summary>
internal struct TemplateText : ITag;

/// <summary>An older copy of a text (local history) shown beside it: the text it is compared with.</summary>
internal struct ComparedWith(Entity target) : ILinkComponent
{
    public Entity Target = target;

    public readonly Entity GetIndexedValue() => Target;
}

/// <summary>The lines that differ between a text (old) and the one it is <see cref="ComparedWith"/> (new), as that one's buffer was at <see cref="Version"/>.</summary>
internal struct LineChanges(LineDiff diff, int version) : IComponent
{
    public LineDiff Diff = diff;
    public int Version = version;
}
