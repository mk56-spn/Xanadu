using System.Collections.Generic;
using System.IO;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A place to go to: in a text of the session, or in a module's file by its path (opened in its tab); with neither, in the engine's own names.</summary>
internal readonly record struct CodePlace(Entity Text, string? Path, int Line, int Column)
{
    /// <summary>The tab the engine's own names (<see cref="XSlang.ModuleOutline.Engine"/>) are shown in: no file has them.</summary>
    public const string EngineLabel = "engine (built in)";

    /// <summary>A module's file as its tab names it.</summary>
    public static string LabelOf(string path) => SpineSources.Holds(path) ? SpineSources.Label(path)
        : System.IO.Path.GetRelativePath(SlangShaders.LibraryPath ?? "", path).Replace('\\', '/');
}

/// <summary>
/// Call Hierarchy's tree (Ctrl+Alt+H): the functions that call the one at the caret, each opened (Right, or a press on
/// its mark) to the functions that call it, and so on, across the stack's files and the library's modules
/// (<see cref="SlangCallHierarchy"/>). A function already on its own branch is marked as recursive and goes no further.
/// What it shows is rows for a <see cref="CodeListPopup"/>; going to a row is its first call.
/// </summary>
internal sealed class CallHierarchyList
{
    private sealed class Node(SlangCaller caller, Node? parent)
    {
        public readonly SlangCaller Caller = caller;
        public readonly Node? Parent = parent;
        public readonly int Depth = parent is null ? 0 : parent.Depth + 1;
        public List<Node>? Children;
        public bool Open;
        public bool Recursive;
    }

    private readonly List<(string Label, Entity Text, string? Path)> _sources = [];
    private SlangCallHierarchy? _index;
    private List<Node> _top = [];
    private readonly List<Node> _shown = [];

    /// <summary>The function asked about.</summary>
    public string Name { get; private set; } = "";

    public List<CodeListRow> Rows { get; } = [];

    /// <summary>
    /// Reads the stack's <paramref name="files"/> and the library's modules (the <paramref name="shown"/> text as it is, when it
    /// is one of them) and finds the function at its caret; false when there is none there.
    /// </summary>
    public bool Start(List<Entity> files, Entity shown)
    {
        _sources.Clear();
        var texts = new List<IReadOnlyList<string>>();
        foreach (Entity file in files)
            Add(Texts.Label(file), file, null, Texts.Buffer(file).Lines);
        string? path = shown.TryGetComponent(out FilePath at) ? at.Value : null;
        foreach ((string module, string text) in SlangShaders.LibraryModules())
            Add(Path.GetFileName(module), default, module, module == path ? Texts.Buffer(shown).Lines : text.Split('\n'));
        int current = _sources.FindIndex(source => source.Text == shown || path is not null && source.Path == path);
        if (current < 0)
        {
            current = _sources.Count;
            Add(Texts.Label(shown), shown, null, Texts.Buffer(shown).Lines);
        }

        _index = new SlangCallHierarchy(texts);
        var buffer = Texts.Buffer(shown);
        if (_index.FunctionAt(current, buffer.Line, buffer.Column) is not { } name)
            return false;
        Name = name;
        _top = [.. _index.Callers(name).Select(caller => new Node(caller, null))];
        Flatten();
        return true;

        void Add(string label, Entity text, string? module, IReadOnlyList<string> lines)
        {
            _sources.Add((label, text, module));
            texts.Add(lines);
        }
    }

    /// <summary>Opens (<paramref name="open"/> true) or closes a row's branch, or flips it; gives the row to choose after.</summary>
    public int Toggle(int row, bool? open = null)
    {
        if (row < 0 || row >= _shown.Count || _index is null)
            return row;
        Node node = _shown[row];
        bool want = open ?? !node.Open;
        if (!want && !node.Open)
            return node.Parent is { } parent ? _shown.IndexOf(parent) : row;
        if (want && node.Children is null)
        {
            node.Recursive = node.Caller.Name == Name || Above(node).Any(up => up.Caller.Name == node.Caller.Name);
            node.Children = node.Recursive ? [] : [.. _index.Callers(node.Caller.Name).Select(caller => new Node(caller, node))];
        }

        node.Open = want;
        Flatten();
        return want && node.Children is [_, ..] ? row + 1 : row;
    }

    /// <summary>Where a row's function first calls the one above it.</summary>
    public CodePlace Place(int row)
    {
        CallSite call = _shown[row].Caller.Calls[0];
        (string _, Entity text, string? path) = _sources[call.File];
        return new CodePlace(text, path, call.Line, call.Column);
    }

    private static IEnumerable<Node> Above(Node node)
    {
        for (Node? up = node.Parent; up is not null; up = up.Parent)
            yield return up;
    }

    private void Flatten()
    {
        _shown.Clear();
        Rows.Clear();
        foreach (Node node in _top)
            Show(node);
    }

    private void Show(Node node)
    {
        _shown.Add(node);
        SlangCaller caller = node.Caller;
        string mark = node.Recursive ? "↺" : node.Children is [] ? "·" : node.Open ? "-" : "+";
        string calls = caller.Calls.Count > 1 ? $"  ×{caller.Calls.Count}" : "";
        Rows.Add(new CodeListRow(node.Depth, mark, caller.Name + calls, $"{_sources[caller.File].Label}:{caller.Calls[0].Line + 1}"));
        if (node.Open)
            foreach (Node child in node.Children ?? [])
                Show(child);
    }
}
