using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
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
    internal Rect2 PreviewArea()
    {
        Rect2 slot = UiLayout.Box(_slots.Preview.Entity);
        return FillPreview ?? _expand?.Follow(slot) ?? slot;
    }

    /// <summary>The stack's name, as its files' labels carry it.</summary>
    private string _stack;

    /// <summary>The stack's files, in name order (<see cref="StackText"/> on the session).</summary>
    private List<Entity> _files => Texts.StackFiles(_session);
    public List<Entity> FileTabs => _files;

    /// <summary>The stack's file of that name; null for none.</summary>
    private Entity FileNamed(string name) => Texts.Find<StackText>(_session, name);

    /// <summary>Of the texts just <paramref name="made"/>, the file a stack opens on (<see cref="FirstOpen"/>).</summary>
    private static Entity FirstFile(string stack, IReadOnlyList<StackFile> files, List<Entity> made)
    {
        string name = FirstOpen(stack, files).Name;
        return made.Find(text => Texts.Label(text) == name) is { IsNull: false } first ? first : made[0];
    }

    /// <summary>The kinds of file "+ FILE" offers, made the first time it is pressed.</summary>
    private FilePresets? _presets;

    /// <summary>Goes up as files are added, renamed and removed.</summary>
    private int _structure;

    /// <summary>Each file's look on the strip, worked out again only when the texts change.</summary>
    private List<FileLook> _looks = [];
    private int _looksVersion = -1;

    /// <summary>
    /// The file a stack opens on: the file it is (a Spine module, <c>Spine/game/swarm/play</c> is <c>game/swarm/play.xs</c>),
    /// else the one with its graph, else its shade, else the first.
    /// </summary>
    private static StackFile FirstOpen(string stack, IReadOnlyList<StackFile> files) =>
        files.FirstOrDefault(file => stack.EndsWith("/" + file.Name[..^XsStack.Extension.Length], StringComparison.Ordinal))
        ?? files.FirstOrDefault(file => ShaderStack.RolesOf(file.Text).Contains(StackRole.Graph))
        ?? files.FirstOrDefault(file => ShaderStack.RolesOf(file.Text).Contains(StackRole.Shade))
        ?? files[0];

    /// <summary>A text for each file; the texts made, in name order.</summary>
    private List<Entity> MakeFiles(IReadOnlyList<StackFile> files) =>
        [.. files.OrderBy(file => file.Name, StringComparer.Ordinal).Select(file => Texts.StackFile(_session, file))];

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
        _history.Clear();
        // The new texts are made before the old go, so the views move onto them first.
        List<Entity> old = [.. Texts.All(_session)];
        CodeViews.Reset(_session, FirstFile(stack, files, MakeFiles(files)));
        foreach (Entity text in old)
            text.DeleteEntity();
        (_global, _globalAt) = ([], []);
        _session.GetComponent<CompileState>().Loading = true;
        Changed();
        ListProblems();
    }

    /// <summary>The label Slang's errors carry for a text's own lines.</summary>
    private string LabelOf(Entity text) => ShaderStack.Label(_stack, Texts.Label(text));

    /// <summary>The texts as one, as the compile reads them, and where each one is in it.</summary>
    internal (string Text, List<Placed> Places) Joined() => StackTexts.Join(_stack, _files, Files, LabelOf);

    private static (Entity Text, int Line)? Unjoin(List<Placed> places, int line) => StackTexts.Unjoin(places, line);

    /// <summary>Puts a text in the first tab of the view with the keys, or shows the view that has it already.</summary>
    private void OpenFile(Entity tab)
    {
        if (CodeViews.Showing(_session, tab) is { } showing)
            CodeViews.Select(showing);
        Focused.OpenFile(tab);
        ListProblems();
    }

    /// <summary>Shows the stack's file of that name in the first tab, with the keys; nothing for a name it hasn't got.</summary>
    public void ShowFile(string name)
    {
        if (FileNamed(name) is not { IsNull: false } tab)
            return;
        OpenFile(tab);
        Focus();
    }

    /// <summary>The stack's files beside the code; none for one text.</summary>
    private readonly FileColumn? _fileColumn;
    private readonly NavigationHistory _history = new();

    /// <summary>Records the focused caret spot before a jump, for Ctrl+Alt+Left/Right.</summary>
    public void RecordJump() => _history.Push(Focused.Shown, Texts.Buffer(Focused.Shown).Line, Texts.Buffer(Focused.Shown).Column);

    /// <summary>Ctrl+Alt+Left/Right: steps back or forward through recorded caret locations.</summary>
    public bool Navigate(int delta)
    {
        TextBuffer shown = Texts.Buffer(Focused.Shown);
        if (_history.Step(delta, Focused.Shown, shown.Line, shown.Column) is not { } spot)
            return false;
        OpenFile(spot.Text);
        Texts.Buffer(Focused.Shown).Place(spot.Line, spot.Column);
        return true;
    }

    /// <summary>F2 / Shift+F2: jumps to the next or previous problem in the open file (or stack).</summary>
    public bool NextProblem(bool backward)
    {
        TextBuffer shown = Texts.Buffer(Focused.Shown);
        if (NavigationHistory.NextProblem(_shownProblems, _listed, Focused.Shown, shown.Line, shown.Column, backward) is not { } hit)
            return false;
        RecordJump();
        OpenFile(hit.Text);
        Focused.Place(hit.Line, hit.Column);
        return true;
    }

    /// <summary>Opens the other file declaring the name at <paramref name="group"/>'s caret, on its declaration; false when none does.</summary>
    public bool GoToStackFile(EditorGroup group, TextBuffer buffer)
    {
        if (StackTexts.Elsewhere(_files, buffer) is not (Entity tab, int line, int column))
            return false;
        CodeViews.Select(group);
        RecordJump();
        OpenFile(tab);
        Texts.Buffer(Main).Place(line, column);
        return true;
    }

    /// <summary>Opens the stack's file declaring <paramref name="name"/> on its declaration, with the keys; false when none does.</summary>
    public bool ShowDeclaration(string name)
    {
        if (StackTexts.Declared(_files, name) is not (Entity tab, int line, int column))
            return false;
        OpenFile(tab);
        Texts.Buffer(Main).Place(line, column);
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
            TextBuffer buffer = Texts.Buffer(Focused.Shown);
            if (_caretRead != (buffer, buffer.Version, buffer.Line))
            {
                _caretRead = (buffer, buffer.Version, buffer.Line);
                _caretName = _files.Exists(file => Texts.Buffer(file) == buffer) ? SlangOutline.At(SlangOutline.Find(buffer.Text), buffer.Line)?.Name : null;
            }
            return _caretName;
        }
    }

    /// <summary>The stack's files other than <paramref name="shown"/>, as they are now.</summary>
    public IEnumerable<string> OtherFiles(TextBuffer shown) => _files.Select(Texts.Buffer).Where(buffer => buffer != shown).Select(buffer => buffer.Text);

    private HashSet<StackRole> Roles() => [.. _files.SelectMany(file => ShaderStack.RolesOf(Texts.Buffer(file).Text))];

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
        string name = ShaderStack.FreeName(_files.Select(Texts.Label), preset.Stem);
        AddFile(name, preset.Text(name));
    }

    /// <summary>Adds a file named <paramref name="name"/> with <paramref name="text"/> to the stack, opens and focuses it.</summary>
    public void AddFile(string name, string text)
    {
        Entity tab = Texts.StackFile(_session, new StackFile(name, text));
        Changed();
        OpenFile(tab);
        Focus();
    }

    /// <summary>Puts up the kinds of file to add to the stack, over the code; one picked is added and opened.</summary>
    public void AskNewFile() => ShowPresets();

    /// <summary>Asks, then takes a file out of the stack, closing its tabs.</summary>
    public void AskRemoveFile(string name)
    {
        if (FileNamed(name) is not { IsNull: false } gone || _files.Count <= 1)
            return;
        Focused.Ask(new EditorQuestion($"Remove {name}?", "Its code goes from the stack; saving deletes the file.", "REMOVE", () =>
        {
            foreach (EditorGroup group in CodeViews.Of(_session))
                group.Drop(gone, _files.First(file => file != gone));
            _history.Drop(gone);
            gone.DeleteEntity();
            Changed();
            ListProblems();
            Focus();
        }));
    }

    /// <summary>Gives a file the name typed for it (<c>.xs</c> added), when it is a free, plain one.</summary>
    public void RenameStackFile(string old, string typed)
    {
        string name = XsStack.Is(typed) ? typed : typed + XsStack.Extension;
        if (name == old || FileNamed(old) is not { IsNull: false } tab)
            return;
        if (!ShaderStack.IsFileName(name) || _files.Exists(file => string.Equals(Texts.Label(file), name, StringComparison.OrdinalIgnoreCase)))
        {
            Toasts?.ShowStatus($"{name} can't be a file of this stack: letters, digits, _ and - (and / for folders), a name the stack hasn't got");
            return;
        }

        tab.GetComponent<Name>() = new Name(name);
        Changed();
    }

    /// <summary>The files changed: everything that reads the whole reads it again, and it compiles now.</summary>
    private void Changed()
    {
        _structure++;
        _session.AddTag<CompileNow>();
    }

    /// <summary>What stops the preview running what it shows (<see cref="IEditorPreview.Problem"/>), as last listed.</summary>
    private string? _running;

    /// <summary>The preview's running problem into the list, when it changed.</summary>
    internal void ShowRunning(string? problem)
    {
        if (problem == _running)
            return;
        _running = problem;
        ListProblems();
    }

    /// <summary>
    /// The list under the preview: the global problems, then the open text's, then the other files', each of those
    /// named by its file. Suggestions stay off it: they show only when hovered in the code.
    /// </summary>
    internal void ListProblems()
    {
        var (shown, listed) = (new List<SlangProblem>(_global), new List<Entity>(_globalAt));
        if (DeviceRecovery.Problem is { } recovered) { shown.Insert(0, new SlangProblem(0, 0, recovered, SlangSeverity.Warning)); listed.Insert(0, default); }
        if (_running is { } running) { shown.Add(new SlangProblem(0, 0, running, SlangSeverity.Error)); listed.Add(default); }
        if (_compareProblem is { } compare) { shown.Add(new SlangProblem(0, 0, compare, SlangSeverity.Error)); listed.Add(default); }
        foreach (Entity tab in _files.OrderBy(file => file != Main))
        {
            foreach (SlangProblem problem in Texts.Problems(tab))
            {
                if (problem.Severity == SlangSeverity.Suggestion)
                    continue;
                shown.Add(tab == Main ? problem : problem with { Message = $"{Texts.Label(tab)} · {problem.Message}" });
                listed.Add(tab);
            }
        }

        (_shownProblems, _listed) = (shown, listed);
        _offered = [.. shown.Select((problem, i) => listed[i] is { IsNull: false } tab ? Fixes.For(problem, Texts.Buffer(tab)) : [])];
        _chrome.FixPicked = Fix;
    }

    /// <summary>Each listed problem's fixes, in step with the list.</summary>
    private List<List<SlangFix>> _offered = [];

    private ProblemFixes Fixes => field ??= new ProblemFixes([.. _typeNames, .. EditorLibrary.SnapshotFor(SlangShaders.LibraryPath ?? "").Hints.Namespaces]);

    /// <summary>Opens the problem's text and puts the fix in, the caret staying with the code.</summary>
    private void Fix(SlangProblem problem, string title)
    {
        int index = _shownProblems.IndexOf(problem);
        if (index < 0 || _listed[index] is not { IsNull: false } on)
            return;
        OpenFile(on);
        Fixes.Apply(problem, title, Texts.Buffer(Main), Texts.History(Main));
        Focus();
    }

    /// <summary>The fixes of the problems (suggestions too) on the caret's line of the open file, each with what puts it in.</summary>
    public List<(string Title, Func<bool> Apply)> FixesAtCaret()
    {
        TextBuffer buffer = Texts.Buffer(Main);
        var fixes = new List<(string Title, Func<bool> Apply)>();
        foreach (SlangProblem problem in Focused.OnMain ? Texts.Problems(Main) : [])
        {
            if (problem.Line == buffer.Line + 1)
                fixes.AddRange(Fixes.For(problem, buffer).Select(fix => (fix.Title, (Func<bool>)(() => Fixes.Apply(problem, fix.Title, buffer, Texts.History(Main))))));
        }

        return fixes;
    }

    /// <summary>The kinds of file to add, while up, and the files' looks for the explorer, following the files and their problems.</summary>
    private void DrawFiles(MoonWorks.Input.Inputs? inputs)
    {
        FollowPresets(inputs);
        if (_looksVersion != Version)
        {
            _looksVersion = Version;
            _looks = [.. _files.Select(file => new FileLook(Texts.Label(file), ShaderStack.RolesOf(Texts.Buffer(file).Text).Select(role => (StackRole?)role).FirstOrDefault(),
                Texts.Problems(file).Count(problem => problem.Severity == SlangSeverity.Error), Texts.Problems(file).Count(problem => problem.Severity == SlangSeverity.Warning)))];
        }

        string open = Texts.Label(Main);
        _session.GetComponent<StackFilesShown>() = new StackFilesShown { Looks = _looks, Open = open };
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
        if (_fileColumn?.TakePicked() is { } picked && FileNamed(picked) is { IsNull: false } chosen)
        {
            OpenFile(chosen);
            Focus();
            return true;
        }

        return false;
    }
}
