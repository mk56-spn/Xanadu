using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The shader's texts: one, or a stack's files. They are read as a whole (the clips, the warnings, the compile) joined
/// as <see cref="ShaderStack.Join"/> orders them, and every place in the whole maps back to its file (<see cref="Unjoin"/>).
/// </summary>
internal sealed partial class ShaderCodeEditor
{
    /// <summary>Where the preview draws instead of its slot (the whole stage, for a full-size shot); null for its slot.</summary>
    public static Rect2? FillPreview { get; set; }

    /// <summary>The preview's expand button (<see cref="PreviewExpand"/>); none for a full-size shot (<see cref="FillPreview"/>).</summary>
    private PreviewExpand? _expand;

    /// <summary>
    /// The preview's item, given its expand button; for a full-size shot, drawn over the whole UI with no button, so
    /// the shot shows the shader alone.
    /// </summary>
    private Handle Expandable(Handle item, Friflo.Engine.ECS.EntityStore entities)
    {
        _previewItem = item;
        if (FillPreview is not null)
            Xanadu.Ui.Systems.Canvas.CanvasServer.Current.SetZIndex(item, 4096);
        else
            _expand = new PreviewExpand(entities, item);
        return item;
    }

    /// <summary>Where the preview draws this frame: its slot, or the whole stage while expanded (or for a full-size shot).</summary>
    private Rect2 PreviewArea()
    {
        Rect2 slot = UiLayout.Box(_slots.Preview.Entity);
        return FillPreview ?? _expand?.Follow(slot) ?? slot;
    }

    /// <summary>The stack's name, as its files' labels carry it.</summary>
    private string _stack;

    /// <summary>The shader's texts by name: the one text, or each of the stack's files.</summary>
    private readonly List<Tab> _files = [];
    public IReadOnlyList<Tab> FileTabs => _files;

    /// <summary>The kinds of file "+ FILE" offers, made the first time it is pressed.</summary>
    private FilePresets? _presets;

    /// <summary>Goes up as files are added, renamed and removed.</summary>
    private int _structure;

    /// <summary>Each file's look on the strip, worked out again only when the texts change.</summary>
    private List<FileLook> _looks = [];
    private int _looksVersion = -1;

    /// <summary>Where each text was in the whole the clips were read from.</summary>
    private List<Placed> _clipPlaces = [];

    /// <summary>The file a stack opens on: the one with its graph, else its shade, else the first.</summary>
    private static StackFile FirstOpen(IReadOnlyList<StackFile> files) =>
        files.FirstOrDefault(file => ShaderStack.RolesOf(file.Text).Contains(StackRole.Graph))
        ?? files.FirstOrDefault(file => ShaderStack.RolesOf(file.Text).Contains(StackRole.Shade))
        ?? files[0];

    /// <summary>A text for each file, in name order.</summary>
    private void MakeFiles(IReadOnlyList<StackFile> files)
    {
        foreach (StackFile file in files.OrderBy(file => file.Name, StringComparer.Ordinal))
            _files.Add(NewFile(file));
    }

    /// <summary>
    /// Puts another stack's files in place of these (the docs' next step, or the same one fresh from disk): library
    /// tabs close and every edit, problem and scroll goes, and it compiles now. The rest stays as it is (the library
    /// read, completion, the preview), so it takes no longer than the compile.
    /// </summary>
    public void Replace(string stack, IReadOnlyList<StackFile> files)
    {
        if (files.Count == 0)
            files = [ShaderStack.NewStack()];
        _stack = stack;
        _shapeDecided = false;
        _files.Clear();
        _history.Clear();
        MakeFiles(files);
        _groups.Reset(_files.Find(file => file.File == FirstOpen(files).Name) ?? _files[0]);
        _global = [];
        _loading = true;
        Changed();
        ListProblems();
    }

    private static Tab NewFile(StackFile file)
    {
        var buffer = new TextBuffer();
        buffer.Load(file.Text);
        return new Tab(file.Name, null, buffer, new TextHistory(buffer), "") { File = file.Name };
    }

    /// <summary>The label Slang's errors carry for a text's own lines.</summary>
    private string LabelOf(Tab tab) => ShaderStack.Label(_stack, tab.File!);

    /// <summary>The texts as one, as the compile reads them, and where each one is in it.</summary>
    private (string Text, List<Placed> Places) Joined() => StackTexts.Join(_stack, _files, Files, LabelOf);

    private static (Tab Tab, int Line)? Unjoin(List<Placed> places, int line) => StackTexts.Unjoin(places, line);

    /// <summary>Puts a text in the first tab of the view with the keys, or shows the view that has it already.</summary>
    private void OpenFile(Tab tab)
    {
        if (_groups.Showing(tab) is { } showing)
            _groups.Focused = showing;
        Focused.OpenFile(tab);
        ListProblems();
    }

    /// <summary>Each of a stack's files as the file strip shows it, as of the last frame; empty for one text.</summary>
    public IReadOnlyList<FileLook> FileLooks => _looks;

    /// <summary>Every <c>use</c> dependency declared across the open stack's files.</summary>
    public IReadOnlyList<StackDependency> Dependencies =>
        [.. _files.Where(file => file.File is not null).SelectMany(file => StackDependencies.Declared(file.Buffer.Text))];

    /// <summary>The stack's file in the first tab; null for one text.</summary>
    public string? OpenFileName => Main.File;

    /// <summary>Shows the stack's file of that name in the first tab, with the keys; nothing for a name it hasn't got.</summary>
    public void ShowFile(string name)
    {
        if (_files.Find(file => file.File == name) is not { } tab)
            return;
        OpenFile(tab);
        Focus();
    }

    /// <summary>The stack's files beside the code; none for one text.</summary>
    private readonly FileColumn? _fileColumn;
    private readonly NavigationHistory _history = new();

    /// <summary>Records the focused caret spot before a jump, for Ctrl+Alt+Left/Right.</summary>
    public void RecordJump() => _history.Push(Focused.Shown, Focused.Shown.Buffer.Line, Focused.Shown.Buffer.Column);

    /// <summary>Ctrl+Alt+Left/Right: steps back or forward through recorded caret locations.</summary>
    public bool Navigate(int delta)
    {
        if (_history.Step(delta, Focused.Shown, Focused.Shown.Buffer.Line, Focused.Shown.Buffer.Column) is not { } spot)
            return false;
        OpenFile(spot.Tab);
        Focused.Shown.Buffer.Place(spot.Line, spot.Column);
        return true;
    }

    /// <summary>F2 / Shift+F2: jumps to the next or previous problem in the open file (or stack).</summary>
    public bool NextProblem(bool backward)
    {
        if (NavigationHistory.NextProblem(_shownProblems, _listed, Focused.Shown, Focused.Shown.Buffer.Line, Focused.Shown.Buffer.Column, backward) is not { } hit)
            return false;
        RecordJump();
        OpenFile(hit.Tab);
        Focused.Shown.Buffer.Place(hit.Line, hit.Column);
        return true;
    }

    /// <summary>Opens the other file declaring the name at <paramref name="group"/>'s caret, on its declaration; false when none does.</summary>
    public bool GoToStackFile(EditorGroup group, TextBuffer buffer)
    {
        if (StackTexts.Elsewhere(_files, buffer) is not (Tab tab, int line, int column))
            return false;
        _groups.Focused = group;
        RecordJump();
        OpenFile(tab);
        Main.Buffer.Place(line, column);
        return true;
    }

    /// <summary>Opens the stack's file declaring <paramref name="name"/> on its declaration, with the keys; false when none does.</summary>
    public bool ShowDeclaration(string name)
    {
        if (StackTexts.Declared(_files, name) is not (Tab tab, int line, int column))
            return false;
        OpenFile(tab);
        Main.Buffer.Place(line, column);
        Focus();
        return true;
    }

    private (TextBuffer Buffer, int Version, int Line) _caretRead;
    private string? _caretName;

    /// <summary>The name of the top declaration the caret is in, in the stack's file with the keys; null outside one.</summary>
    public string? CaretDeclaration
    {
        get
        {
            TextBuffer buffer = Focused.Shown.Buffer;
            if (_caretRead != (buffer, buffer.Version, buffer.Line))
            {
                _caretRead = (buffer, buffer.Version, buffer.Line);
                _caretName = _files.Exists(file => file.Buffer == buffer) ? SlangOutline.At(SlangOutline.Find(buffer.Text), buffer.Line)?.Name : null;
            }
            return _caretName;
        }
    }

    /// <summary>The stack's files other than <paramref name="shown"/>, as they are now.</summary>
    public IEnumerable<string> OtherFiles(TextBuffer shown) => _files.Where(file => file.Buffer != shown).Select(file => file.Buffer.Text);

    private HashSet<StackRole> Roles() => [.. _files.SelectMany(file => ShaderStack.RolesOf(file.Buffer.Text))];

    /// <summary>Puts up the kinds of file to add, over the code; the code lets go of the keys meanwhile.</summary>
    private void ShowPresets()
    {
        _presets ??= new FilePresets(_entities);
        _presets.Show(UiLayout.Box(Focused.Code.Entity), Roles());
        Focused.Editor.RemoveTag<TextEditorFocused>();
    }

    /// <summary>The preset list's answer, every frame it is up: a kind picked adds its file; Escape or CANCEL lets it go.</summary>
    private void FollowPresets(MoonWorks.Input.Inputs? inputs)
    {
        if (FilePresets.StartOpen && UiLayout.Box(Focused.Code.Entity).Size.X > 0)
        {
            FilePresets.StartOpen = false;
            ShowPresets();
        }

        if (_presets is not { Open: true } presets)
            return;
        if (inputs?.Keyboard.IsPressed(MoonWorks.Input.KeyCode.Escape) == true)
            presets.Cancel();
        if (presets.Take(out bool cancelled) is { } preset)
            AddFile(preset);
        else if (cancelled)
            Focus();
    }

    /// <summary>Adds a file of <paramref name="preset"/>'s kind, opens it and puts its name up for typing.</summary>
    private void AddFile(StackPreset preset)
    {
        string name = ShaderStack.FreeName(_files.Select(file => file.File!), preset.Stem);
        Tab tab = NewFile(new StackFile(name, preset.Text(name, Roles().Contains(StackRole.Graph))));
        _files.Add(tab);
        _files.Sort((a, b) => string.CompareOrdinal(a.File, b.File));
        Changed();
        OpenFile(tab);
        Focus();
    }

    /// <summary>Puts up the kinds of file to add to the stack, over the code; one picked is added and opened.</summary>
    public void AskNewFile() => ShowPresets();

    /// <summary>Asks, then takes a file out of the stack, closing its tabs.</summary>
    public void AskRemoveFile(string name)
    {
        if (_files.Find(file => file.File == name) is not { } gone || _files.Count <= 1)
            return;
        Focused.Ask(new EditorQuestion($"Remove {name}?", "Its code goes from the stack; saving deletes the file.", "REMOVE", () =>
        {
            foreach (EditorGroup group in _groups.All)
                group.Drop(gone, _files.First(file => file != gone));
            _history.Drop(gone);
            _files.Remove(gone);
            Changed();
            ListProblems();
            Focus();
        }));
    }

    /// <summary>Gives a file the name typed for it (<c>.slang</c> added), when it is a free, plain one.</summary>
    public void RenameStackFile(string old, string typed)
    {
        string name = typed.EndsWith(ShaderStack.Extension, StringComparison.OrdinalIgnoreCase) ? typed : typed + ShaderStack.Extension;
        if (name == old || _files.Find(file => file.File == old) is not { } tab)
            return;
        if (!ShaderStack.IsFileName(name) || _files.Exists(file => string.Equals(file.File, name, StringComparison.OrdinalIgnoreCase)))
        {
            Toasts?.ShowStatus($"{name} can't be a file of this stack: letters, digits, _ and - (and / for folders), a name the stack hasn't got");
            return;
        }

        tab.File = tab.Label = name;
        _files.Sort((a, b) => string.CompareOrdinal(a.File, b.File));
        Changed();
    }

    /// <summary>The files changed: everything that reads the whole reads it again, and it compiles now.</summary>
    private void Changed()
    {
        _structure++;
        _sinceEdit = Settle;
    }

    /// <summary>What stops the preview running what it shows (<see cref="IEditorPreview.Problem"/>), as last listed.</summary>
    private string? _running;

    /// <summary>The preview's frame, then its running problem into the list when it changed.</summary>
    private void UpdateView()
    {
        _view.Update(_pointer, _tuning);
        if (_view.Problem == _running)
            return;
        _running = _view.Problem;
        ListProblems();
    }

    /// <summary>
    /// The list under the preview: the global problems, then the open text's, then the other files', each of those
    /// named by its file.
    /// </summary>
    private void ListProblems()
    {
        var shown = new List<SlangProblem>(_global);
        if (_running is { } running)
            shown.Add(new SlangProblem(0, 0, running, Warning: false));
        var listed = new List<Tab?>(shown.Select(_ => (Tab?)null));
        foreach (Tab tab in _files.OrderBy(file => file != Main))
        {
            foreach (SlangProblem problem in tab.Problems)
            {
                shown.Add(tab == Main || tab.File is null ? problem : problem with { Message = $"{tab.File} · {problem.Message}" });
                listed.Add(tab);
            }
        }

        (_shownProblems, _listed) = (shown, listed);
        _offered = [.. shown.Select((problem, i) => listed[i] is { } tab ? Fixes.For(problem, tab.Buffer) : [])];
        _chrome.FixPicked = Fix;
    }

    /// <summary>Each listed problem's fixes, in step with the list.</summary>
    private List<List<SlangFix>> _offered = [];

    private ProblemFixes Fixes => field ??= new ProblemFixes([.. _typeNames, .. SlangHints.FromLibrary(SlangShaders.LibraryPath ?? "").Namespaces]);

    /// <summary>Opens the problem's text and puts the fix in, the caret staying with the code.</summary>
    private void Fix(SlangProblem problem, string title)
    {
        int index = _shownProblems.IndexOf(problem);
        if (index < 0 || _listed[index] is not { } on)
            return;
        OpenFile(on);
        Fixes.Apply(problem, title, Main.Buffer, Main.History);
        Focus();
    }

    /// <summary>The first fix of a problem on the caret's line of the open file; false when it has none.</summary>
    public bool FixAtCaret()
    {
        for (int i = 0; Focused.OnMain && i < _shownProblems.Count; i++)
        {
            SlangProblem problem = _shownProblems[i];
            if (_listed[i] == Main && problem.Line == Main.Buffer.Line + 1 && Fixes.For(problem, Main.Buffer) is [var first, ..])
                return Fixes.Apply(problem, first.Title, Main.Buffer, Main.History);
        }

        return false;
    }

    /// <summary>The kinds of file to add, while up, and the files' looks for the explorer, following the files and their problems.</summary>
    private void DrawFiles(MoonWorks.Input.Inputs? inputs)
    {
        FollowPresets(inputs);
        if (_looksVersion != Version)
        {
            _looksVersion = Version;
            _looks = [.. _files.Select(file => new FileLook(file.File!, ShaderStack.RolesOf(file.Buffer.Text).Select(role => (StackRole?)role).FirstOrDefault(),
                file.Problems.Count(problem => !problem.Warning), file.Problems.Count(problem => problem.Warning)))];
        }

        if (Main.File is { } open)
            _fileColumn?.Draw(_looks, open);
    }

    private void DisposeFiles()
    {
        _fileColumn?.Dispose();
        _presets?.Dispose();
    }

    /// <summary>A press on the files beside the code, or the kinds-of-file list up: true when either took it.</summary>
    private bool PressFiles()
    {
        if (_presets is { Open: true })
            return true; // the list has the pointer
        if (_fileColumn?.TakePicked() is { } picked && _files.Find(file => file.File == picked) is { } chosen)
        {
            OpenFile(chosen);
            Focus();
            return true;
        }

        return false;
    }
}
