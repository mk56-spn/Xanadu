using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Xanadu.Ui.Editing;
using KeyCode = MoonWorks.Input.KeyCode;

namespace Xanadu.Tools.Shaders;

/// <summary>What the search reads from the tool and where it sends a pick.</summary>
/// <param name="Places">Every folder and stack.</param>
/// <param name="Files">A stack's files as they are now (its unsaved edits, else the folder's).</param>
/// <param name="Opened">The open stack's path.</param>
/// <param name="Open">Opens the stack at a path (from the next frame).</param>
/// <param name="Actions">The tool's own actions, for the palette.</param>
internal sealed record SearchPlaces(
    Func<IReadOnlyList<ShaderPlace>> Places,
    Func<string, IReadOnlyList<StackFile>> Files,
    Func<string?> Opened,
    Action<string> Open,
    Func<IReadOnlyList<PickItem>> Actions);

/// <summary>
/// The shader tool's searches, all in one <see cref="QuickPick"/>, on IntelliJ's keys: Shift twice searches everywhere
/// (stacks, files, names and actions), Ctrl+Shift+N goes to a stack or file, Ctrl+Alt+Shift+N to a name declared in the
/// open stack or the library, Ctrl+Shift+F finds text in every stack and the library, Ctrl+G goes to a line, and
/// Ctrl+Shift+A runs an action by name.
/// </summary>
internal sealed class ShaderSearch(QuickPick pick, SearchPlaces places)
{
    private const float DoubleShift = 0.4f;
    private const int MostFound = 400;

    private float _sinceShift = float.MaxValue;
    private bool _shiftAlone;
    private ShaderCodeEditor? _code;

    /// <summary>Names were listed before the library was read: list them again once it is.</summary>
    private bool _libraryLate;

    /// <summary>A place in another stack, gone to once that stack is open.</summary>
    private (string Stack, string File, int Line, int Column)? _jump;

    /// <summary>Every stack's and library module's lines, read when a text search opens: (stack or null, file, lines).</summary>
    private List<(string? Stack, string File, string[] Lines)> _texts = [];

    public bool Open => pick.Open;

    /// <summary>Opens a search by name (<c>--search=files</c>), for verification shots: files, names, text, line, actions or everything.</summary>
    public static (string Kind, string Query)? Start { get; set; }

    /// <summary>After the UI's systems: the keys that open a search, then the popup itself.</summary>
    public void Update(ShaderCodeEditor? code, MoonWorks.Input.Inputs inputs, float delta)
    {
        _code = code;
        if (code is null)
            return;
        if (_jump is var (stack, file, line, column) && places.Opened() == stack)
        {
            _jump = null;
            code.GoTo(file, line, column);
        }

        if (Start is var (kind, query))
        {
            Start = null;
            Show(kind, query);
        }

        if (_libraryLate && code.Library.Ready is not null)
        {
            _libraryLate = false;
            pick.Refresh();
        }

        MoonWorks.Input.Keyboard keys = inputs.Keyboard;
        bool ctrl = keys.IsDown(KeyCode.LeftControl) || keys.IsDown(KeyCode.RightControl);
        bool shift = keys.IsDown(KeyCode.LeftShift) || keys.IsDown(KeyCode.RightShift);
        bool alt = keys.IsDown(KeyCode.LeftAlt) || keys.IsDown(KeyCode.RightAlt);
        if (!pick.Open)
        {
            if (ctrl && shift && alt && keys.IsPressed(KeyCode.N))
                Show("names");
            else if (ctrl && shift && !alt && keys.IsPressed(KeyCode.N))
                Show("files");
            else if (ctrl && shift && !alt && keys.IsPressed(KeyCode.A))
                Show("actions");
            else if (ctrl && shift && !alt && keys.IsPressed(KeyCode.F))
                Show("text", code.ShownBuffer is { HasSelection: true } shown && shown.Selection.Start.Line == shown.Selection.End.Line ? shown.SelectedText : "");
            else if (ctrl && !shift && !alt && keys.IsPressed(KeyCode.G))
                Show("line");
            else if (ShiftTwice(keys, shift, delta))
                Show("everything");
        }

        pick.Update(inputs);
    }

    /// <summary>Shift pressed twice in quick succession, nothing else between.</summary>
    private bool ShiftTwice(MoonWorks.Input.Keyboard keys, bool shift, float delta)
    {
        _sinceShift += delta;
        bool pressed = keys.IsPressed(KeyCode.LeftShift) || keys.IsPressed(KeyCode.RightShift);
        if (keys.AnyPressed && !pressed)
            _shiftAlone = false;
        if (!pressed)
            return false;
        bool twice = _shiftAlone && _sinceShift < DoubleShift && shift;
        (_sinceShift, _shiftAlone) = (twice ? float.MaxValue : 0, !twice);
        return twice;
    }

    public void Show(string kind, string query = "")
    {
        switch (kind)
        {
            case "files": pick.Show("GO TO FILE", "Ctrl+Shift+N · stacks, their files, the library", q => Rank(Files(), q), query); break;
            case "names": pick.Show("GO TO NAME", "Ctrl+Alt+Shift+N · declared in the stack or the library", q => Rank(Names(library: true), q), query); break;
            case "text": _texts = Texts(); pick.Show("FIND IN FILES", "Ctrl+Shift+F · every stack and the library", Found, query); break;
            case "line": pick.Show("GO TO LINE", "Ctrl+G · line, or line:column", Line, query); break;
            case "actions": pick.Show("ACTIONS", "Ctrl+Shift+A", q => Rank(Actions(), q), query); break;
            default: pick.Show("SEARCH EVERYWHERE", "Shift Shift · stacks, files, names, actions", q => Rank([.. Files(), .. Names(library: q.Length > 1), .. Actions()], q), query); break;
        }
    }

    /// <summary>Opens a stack, then (with a file) goes to a line and column of it once it is open.</summary>
    private void Jump(string stack, string? file, int line, int column)
    {
        places.Open(stack);
        _jump = file is null ? null : (stack, file, line, column);
    }

    private static List<PickItem> Rank(IEnumerable<PickItem> items, string query) => FuzzyMatch.Rank(items, item => item.Name, query);

    private ShaderCodeEditor Code => _code!;

    /// <summary>Every stack, the open stack's files and the library's modules.</summary>
    private List<PickItem> Files()
    {
        var items = new List<PickItem>();
        foreach (ShaderPlace place in places.Places().Where(place => place.Stack))
        {
            string path = place.Path;
            items.Add(new PickItem(Relative(path), "", "stack", () => Jump(path, null, 0, 0)));
        }

        foreach (Tab tab in Code.FileTabs.Where(tab => tab.File is not null))
        {
            string file = tab.File!;
            items.Add(new PickItem(file, "open stack", "file", () => Code.GoTo(file, 0, 0)));
        }

        foreach ((string path, _) in SlangShaders.LibraryModules())
            items.Add(new PickItem(LibraryName(path), "library", "module", () => Code.GoTo(null, 0, 0, new LibraryPlace(path, 0, 0))));
        return items;
    }

    /// <summary>The top declarations in the open stack's files, and (once read) every public name of the library.</summary>
    private List<PickItem> Names(bool library)
    {
        var items = new List<PickItem>();
        foreach (Tab tab in Code.FileTabs)
        {
            string? file = tab.File;
            foreach (OutlineEntry entry in SlangOutline.Find(tab.Buffer.Text))
                items.Add(new PickItem(entry.Name, $"{file ?? tab.Label}:{entry.Line + 1}", "code", () => Code.GoTo(file, entry.Line, entry.Column)));
        }

        _libraryLate |= library && Code.Library.Ready is null;
        if (library && Code.Library.Ready is not null)
        {
            foreach ((string name, LibraryPlace place) in Code.Library.Declarations.All.Distinct())
                items.Add(new PickItem(name, $"{LibraryName(place.Path)}:{place.Line + 1}", "library", () => Code.GoTo(null, 0, 0, place)));
        }

        return items;
    }

    private List<PickItem> Actions() =>
    [
        .. places.Actions(),
        new("Find", "Ctrl+F", "action", () => Code.Find(replace: false)),
        new("Replace", "Ctrl+R", "action", () => Code.Find(replace: true)),
        new("Go to file", "Ctrl+Shift+N", "action", () => Show("files")),
        new("Go to name", "Ctrl+Alt+Shift+N", "action", () => Show("names")),
        new("Find in files", "Ctrl+Shift+F", "action", () => Show("text")),
        new("Go to line", "Ctrl+G", "action", () => Show("line")),
        new("Search everywhere", "Shift Shift", "action", () => Show("everything")),
    ];

    /// <summary>Line (from 1), or line:column, in the text shown.</summary>
    private IReadOnlyList<PickItem> Line(string query)
    {
        string[] parts = query.Trim().Split(':');
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int line) || line < 1)
            return [];
        int column = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int c) ? Math.Max(1, c) : 1;
        int lines = Code.ShownBuffer.Lines.Count;
        line = Math.Min(line, lines);
        return [new PickItem($"Go to line {line}, column {column}", $"of {lines}", "line", () => Code.GoTo(null, line - 1, column - 1))];
    }

    /// <summary>The open stack as it is now, every other stack as edited or saved, and the library's modules.</summary>
    private List<(string? Stack, string File, string[] Lines)> Texts()
    {
        var texts = new List<(string?, string, string[])>();
        foreach (Tab tab in Code.FileTabs)
            texts.Add((null, tab.File ?? tab.Label, [.. tab.Buffer.Lines]));
        foreach (ShaderPlace place in places.Places().Where(place => place.Stack))
        {
            foreach (StackFile file in places.Files(place.Path))
                texts.Add((place.Path, file.Name, file.Text.Split('\n')));
        }

        foreach ((string path, string text) in SlangShaders.LibraryModules())
            texts.Add(("", path, text.Split('\n')));
        return texts;
    }

    /// <summary>Every line holding the query, ignoring case: the open stack first, then the others, then the library.</summary>
    private IReadOnlyList<PickItem> Found(string query)
    {
        if (query.Trim().Length < 2)
            return [];
        var items = new List<PickItem>();
        foreach ((string? stack, string file, string[] lines) in _texts)
        {
            // The open stack's own files are read live; skip its copy on disk.
            if (stack is { Length: > 0 } && stack == places.Opened())
                continue;
            for (int line = 0; line < lines.Length && items.Count < MostFound; line++)
            {
                int column = lines[line].IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (column < 0)
                    continue;
                int at = line;
                string where = stack is null ? $"{file}:{line + 1}" : stack.Length == 0 ? $"{LibraryName(file)}:{line + 1}" : $"{Relative(stack)}/{file}:{line + 1}";
                Action go = stack is null ? () => Code.GoTo(file, at, column)
                    : stack.Length == 0 ? () => Code.GoTo(null, 0, 0, new LibraryPlace(file, at, column))
                    : () => Jump(stack, file, at, column);
                items.Add(new PickItem(lines[line].Trim(), where, stack is null ? "open" : stack.Length == 0 ? "library" : "stack", go));
            }
        }

        return items;
    }

    private static string Relative(string path) =>
        path.StartsWith(ShaderStacks.Store.Root, StringComparison.Ordinal) ? path[ShaderStacks.Store.Root.Length..].TrimStart('/') : path;

    private static string LibraryName(string path) => Path.GetRelativePath(SlangShaders.LibraryPath ?? "", path).Replace('\\', '/');
}
