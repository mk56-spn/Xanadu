using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// One view of the code in a session (<see cref="ShaderCodeEditor"/>): a UI text editor, the strip of its open
/// texts over it, and its completion list, hover box, right-click menu and question box. Its first tab is always a
/// text of the shader (the one text, or one of the stack's files); the tabs after it are library modules gone to
/// (Ctrl+B, Ctrl+click), read-only until the first try at an edit is answered yes. A session has one view, or two side
/// by side (<see cref="CodeViews"/>); the texts are the session's, so a file open in both is one text. The view is its
/// column node (<see cref="CodeView"/>, this object its <see cref="ViewParts"/>) and its tabs are entities in its strip
/// (<see cref="EditorTab"/>): the one shown is <see cref="Picked"/>, the stack's file shown last <see cref="LastFile"/>.
/// </summary>
internal sealed class EditorGroup : IDisposable
{
    private readonly ShaderCodeEditor _session;
    private readonly UiNode _column, _code;
    private readonly Entity _editor;
    private readonly SlangEditorHost _host;
    private readonly EditorTabs _strip;
    private readonly CompletionPopup _popup;
    private readonly HoverPopup _hover;
    private readonly UsagesPopup _usages;
    private readonly CodeAssists _assists;
    private readonly FindBar _find;
    private readonly CodeNavigation _go;
    private readonly LinkHover _link;

    /// <param name="row">The row of views it is a column of.</param>
    /// <param name="parent">The canvas item its code and boxes draw under.</param>
    /// <param name="alone">Whether its tab strip shows with only the shader's own tab (and offers SPLIT and CLOSE).</param>
    public EditorGroup(ShaderCodeEditor session, UiNode row, Handle parent, Entity first, SlangHints hints,
        SlangColours colours, bool alone, bool closes, bool world)
    {
        _session = session;
        EntityStore entities = session.Session.Store;
        _column = row.Column().Grow().Cross(StackCrossAlignment.Stretch).With(new ViewParts(this)).With(new Owner(session.Session)).Tag<CodeView>();
        _strip = new EditorTabs(entities, _column, alone, closes, gpu: world);
        UiNode find = _column.Column().Cross(StackCrossAlignment.Stretch);
        _code = _column.Column().Grow().With(new PointerAt());
        _editor = TextEditors.Create(_code, parent, Texts.Buffer(first).Text);
        _editor.GetComponent<TextEditor>().World = world ? new TextEditorWorld() : null;
        _find = new FindBar(find, _editor);

        // Made after the code, so the boxes draw over it; the list over a hover box.
        Rect2 code = UiLayout.Box(_code.Entity);
        IRectCanvas canvas = HostPlatform.NewCanvas();
        _hover = new HoverPopup(canvas, CanvasChildren.Child(parent), code) { Elsewhere = Others };
        _popup = new CompletionPopup(canvas, CanvasChildren.Child(parent), code) { Elsewhere = Others };
        _usages = new UsagesPopup(canvas, CanvasChildren.Child(parent), code);
        _host = new SlangEditorHost(hints, colours, _popup, _usages) {
            Ide = new SlangIdeActions(Save, (buffer, what) => _go!.Ask(buffer, what), _session.NextProblem, SwitchTab, CloseCurrentTab, _session.Navigate,
                usage => _go!.Jump(usage.At)),
            Elsewhere = () => _session.OtherFiles(_editor.GetComponent<TextEditor>().Buffer),
            EntryColours = ShaderStack.Roles.SelectMany(role => ShaderStack.Entries(role).Select(name => (name, role)))
                .ToDictionary(entry => entry.name, entry => StackFileLooks.Colour(entry.role)),
        };
        _popup.Names = _host.Typing;
        var targets = new NameTargets(_host.Analysis, () => Shown, () => _session.Library);
        _link = new LinkHover(_editor, targets);
        Jumps = new ViewJumps(this, _session, _link);
        _go = new CodeNavigation(targets, _usages, new NavigationParts(Jumps.Go, () => Texts.Edited(Session), text => _session.Toasts?.ShowStatus(text)));
        _assists = new CodeAssists(_host, _popup, _usages, new SignaturePopup(canvas, CanvasChildren.Child(parent), code) { Elsewhere = Others, Names = _host.Typing },
            new CodeListPopup(canvas, CanvasChildren.Child(parent), code), new AssistParts(() => _editor.GetComponent<TextEditor>().History,
                session.FixesAtCaret, () => (_session.FileTabs, Shown), _go.Jump, text => _session.Toasts?.ShowStatus(text), _session.AddFile));
        CodeMenu.Attach(_editor, _host, _assists, Focus);
        Reset(first);
    }

    /// <summary>The session it is a view of.</summary>
    public Entity Session => _session.Session;

    /// <summary>The stack's files other than the one shown here, for completion and hovers across files.</summary>
    private IEnumerable<string> Others() => _session.OtherFiles(_editor.GetComponent<TextEditor>().Buffer).Select(file => Texts.Buffer(file).Text);

    /// <summary>Asks something over the code before it happens.</summary>
    public void Request(EditorQuestion question) => _strip.Question = question;

    /// <summary>Whether a question over the code is waiting for its answer.</summary>
    public bool Requesting => _strip.Question is not null;

    /// <summary>The tab shown now.</summary>
    private Entity OpenTab => _strip.Tabs.Find(tab => tab.Tags.Has<Picked>());

    private static Entity TextOf(Entity tab) => tab.GetComponent<Subject>().Target;

    /// <summary>The shader's text shown last here (one of the stack's files).</summary>
    public Entity Main => _strip.Tabs.Find(tab => tab.Tags.Has<LastFile>()) is { IsNull: false } last ? TextOf(last) : Texts.StackFiles(Session)[0];

    /// <summary>Whether a text of the shader is the one shown (not a library module or a generated text).</summary>
    public bool OnMain => Texts.IsStack(Shown);

    /// <summary>The text shown now.</summary>
    public Entity Shown => TextOf(OpenTab);

    public UiNode Column => _column;
    public UiNode Code => _code;
    public Entity Editor => _editor;
    public SlangEditorHost Host => _host;
    public CodeAssists Assists => _assists;
    public FindBar Find => _find;
    public ViewJumps Jumps { get; }
    public EditorTabs Strip => _strip;
    public TextEditorFrame Did => _editor.GetComponent<TextEditor>().Frame;
    public bool Focused => _editor.Tags.Has<TextEditorFocused>();

    /// <summary>Whether one of its tabs is on <paramref name="text"/>.</summary>
    public bool Holds(Entity text) => TabOf(text) is { IsNull: false };

    private Entity TabOf(Entity text) => _strip.Tabs.Find(tab => TextOf(tab) == text);

    /// <summary>Gives the code the keys.</summary>
    public void Focus() => _editor.AddTag<TextEditorFocused>();

    /// <summary>Switches back to the shader's own code tab (leaving a generated tab such as SPIR-V).</summary>
    public void ShowMain() => OpenFile(Main);

    private bool SwitchTab(int delta)
    {
        List<Entity> tabs = _strip.Tabs;
        if (tabs.Count > 1) Show(tabs[(tabs.IndexOf(OpenTab) + delta + tabs.Count) % tabs.Count]);
        return tabs.Count > 1;
    }

    private bool CloseCurrentTab() { if (_strip.Tabs.Count > 1) Close(OpenTab); return _strip.Tabs.Count > 1; }

    /// <summary>Shows a text: its tab if open here, else a new one beside the shown tab.</summary>
    public void OpenFile(Entity text)
    {
        Entity tab = TabOf(text);
        if (tab.IsNull) tab = _strip.Add(text, _strip.Tabs.IndexOf(OpenTab) + 1);
        Show(tab);
    }

    /// <summary>A file left the stack: its tab closes here, <paramref name="instead"/> opening when it was the only tab.</summary>
    public void Drop(Entity gone, Entity instead)
    {
        if (TabOf(gone) is not { IsNull: false } tab)
            return;
        if (_strip.Tabs.Count == 1)
            OpenFile(instead);
        Remove(tab);
    }

    /// <summary>One tab, on <paramref name="text"/>, in place of every other (made, or the docs' next step).</summary>
    public void Reset(Entity text)
    {
        if (!OpenTab.IsNull)
            Leave();
        foreach (Entity tab in _strip.Tabs)
            _strip.Remove(tab);
        Show(_strip.Add(text));
    }

    /// <summary>Opens a library module in its tab (made the first time), the caret on the place, its line a third of the way down.</summary>
    public void Open(LibraryPlace place)
    {
        Entity tab = _strip.Tabs.Find(tab => TextOf(tab).TryGetComponent(out FilePath path) && path.Value == place.Path);
        if (tab.IsNull)
        {
            if (Texts.Module(Session, place.Path) is not { IsNull: false } module)
                return;
            tab = _strip.Add(module);
        }

        Show(tab);
        Place(place.Line, place.Column);
    }

    /// <summary>Puts the caret at a place in the text shown: where it stands when it is well in view, else its line a third of the way down.</summary>
    public void Place(int line, int column)
    {
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        editor.Buffer.Place(line, column);
        int down = editor.Buffer.Line - editor.Layout.Scroll, margin = editor.Layout.VisibleRows / 8;
        if (down < margin || down >= editor.Layout.VisibleRows - margin)
            editor.Layout.Scroll = Math.Max(0, editor.Buffer.Line - editor.Layout.VisibleRows / 3);
    }

    /// <summary>
    /// Shows a text the IDE made (<see cref="GeneratedText"/>) in its tab named <paramref name="label"/>, made the first
    /// time; <paramref name="open"/> false only puts the new text in a tab already there, keeping its scroll.
    /// </summary>
    public void ShowGenerated(string label, string text, bool open)
    {
        Entity tab = _strip.Tabs.Find(tab => Texts.IsGenerated(TextOf(tab)) && Texts.Label(TextOf(tab)) == label);
        if (tab.IsNull)
        {
            if (!open)
                return;
            tab = _strip.Add(Texts.Generated(Session, label, text));
        }

        TextBuffer buffer = Texts.Buffer(TextOf(tab));
        if (buffer.Text != text)
        {
            int line = buffer.Line;
            buffer.Load(text);
            buffer.Place(Math.Min(line, buffer.Lines.Count - 1), 0);
        }

        if (open)
            Show(tab);
    }

    /// <summary>Whether a generated tab named <paramref name="label"/> is open here.</summary>
    public bool HasGenerated(string label) => _strip.Tabs.Exists(tab => Texts.IsGenerated(TextOf(tab)) && Texts.Label(TextOf(tab)) == label);

    /// <summary>Puts a tab's text in the editor, keeping where the last one was scrolled to.</summary>
    private void Show(Entity tab)
    {
        if (Texts.IsStack(TextOf(tab)))
        {
            foreach (Entity other in _strip.Tabs)
                other.RemoveTag<LastFile>();
            tab.AddTag<LastFile>();
        }

        Entity open = OpenTab;
        if (tab == open)
            return;
        if (!open.IsNull)
        {
            Leave();
            open.RemoveTag<Picked>();
        }

        tab.AddTag<Picked>();
        Load(tab);
    }

    private void Leave()
    {
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        _popup.Dismiss(editor.Buffer); _usages.Dismiss(); _assists.Dismiss(); _go.Forget(); _link.Forget();
        OpenTab.GetComponent<FirstRow>().Value = editor.Layout.Scroll;
    }

    /// <summary>Puts a tab's text in the editor.</summary>
    private void Load(Entity tab)
    {
        Entity text = TextOf(tab);
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        editor.Buffer = Texts.Buffer(text);
        editor.History = Texts.History(text);
        editor.Layout.Scroll = tab.GetComponent<FirstRow>().Value;
        editor.ReadOnly = Texts.IsReadOnly(text);
        editor.Dragging = false;
        _host.Load(editor.ReadOnly, XsStack.Is(Texts.Label(text)));
    }

    private void Close(Entity tab)
    {
        if (_strip.Tabs.Count <= 1) return;
        Entity text = TextOf(tab);
        if (Texts.Dirty(text)) _strip.Question = new EditorQuestion($"Close {Texts.Label(text)}?", "Its unsaved changes will be lost.", "DISCARD", () => Remove(tab));
        else Remove(tab);
    }

    /// <summary>Takes a tab away; when it was shown, the one before it (or after, for the first) shows.</summary>
    private void Remove(Entity tab)
    {
        List<Entity> tabs = _strip.Tabs;
        if (tabs.Count <= 1 || tab.IsNull)
            return;
        Entity gone = TextOf(tab);
        if (tab.Tags.Has<Picked>())
        {
            int index = tabs.IndexOf(tab);
            Leave();
            tab.RemoveTag<Picked>();
            Show(tabs[index == 0 ? 1 : index - 1]);
        }

        _strip.Remove(tab);
        if (!_strip.Tabs.Exists(other => other.Tags.Has<LastFile>()) && _strip.Tabs.Find(other => Texts.IsStack(TextOf(other))) is { IsNull: false } file)
            file.AddTag<LastFile>();
        _session.Release(gone);
    }

    /// <summary>Ctrl+S: a library tab writes its module and the shader compiles again; the shader's own goes to the session's owner.</summary>
    private void Save()
    {
        Entity tab = Shown;
        if (Texts.IsStack(tab))
            _session.SaveShader();
        else if (Texts.Dirty(tab))
            _session.SaveModule(tab);
    }

    /// <summary>An edit was tried on a read-only library tab: ask whether to allow it.</summary>
    private void RequestToEdit()
    {
        Entity tab = Shown;
        _strip.Question = new EditorQuestion(
            $"Edit {Texts.Label(tab)}?", "It is the shared library: every shader that imports it changes.", "EDIT ANYWAY", () =>
            {
                tab.RemoveTag<ReadOnly>();
                if (Shown == tab)
                {
                    _editor.GetComponent<TextEditor>().ReadOnly = false;
                    _host.ReadOnly = false;
                }

                Focus();
            });
    }

    /// <summary>Hides the code (the graph board stands in its place) or shows it again.</summary>
    public void Hide(bool hidden)
    {
        _column.Hidden(hidden);
        CanvasServer.Current.SetVisible(_editor.GetComponent<TextEditor>().Item, !hidden);
    }

    public void Follow() =>
        _hover.Bounds = _popup.Bounds = _usages.Bounds = _assists.Signature.Bounds = _assists.List.Bounds = _strip.Code = UiLayout.Box(_code.Entity);

    /// <summary>After the UI's systems: answers its question (true while one is open) and takes its tab presses.</summary>
    public bool PollDialog(MoonWorks.Input.Inputs? inputs)
    {
        _find.Update(inputs);
        bool requesting = _strip.PollDialog(inputs, Focus);
        if (!requesting && Did.Refused && Texts.IsReadOnly(Shown) && !Texts.IsGenerated(Shown))
            RequestToEdit();
        if (requesting || _strip.TakeTab() is not { } tab)
            return requesting;
        if (tab.Close)
            Close(tab.Tab);
        else
            Show(tab.Tab);
        Focus();
        return false;
    }

    /// <summary>Whether its SPLIT, or its CLOSE, was pressed since the last call.</summary>
    public (bool Split, bool Close) TakeView() => _strip.TakeView();

    /// <summary>Completion and the hover box follow the text and the pointer; <paramref name="quietFor"/> is how long typing has rested.</summary>
    public void FollowPopups(EditorLibrary library, float delta)
    {
        _go.Follow(_editor.GetComponent<TextEditor>().Buffer);
        TextEditor editor = _editor.GetComponent<TextEditor>();
        TextBuffer buffer = editor.Buffer;
        TextEditorFrame did = editor.Frame;
        _host.Problems = OnMain ? Texts.Problems(Main) : [];
        _host.ColourConversions = OnMain ? Main.GetComponent<TextProblems>().Conversions : [];
        if (did.SteppedHistory) { _popup.Dismiss(buffer); _usages.Dismiss(); _assists.Dismiss(); _host.StopRename(); }
        if (UsagesPopup.StartOpen && PreviewHandles.StartCaret is null) { UsagesPopup.StartOpen = false; _host.ShowUsages(buffer); }
        _usages.Follow(buffer);
        if (_host.IsRenaming && _popup.Open) _popup.Dismiss(buffer);
        else if (!_host.IsRenaming && !_usages.Open && library.Ready is { } offered) _popup.Follow(buffer, offered, edited: did.Edited && !did.SteppedHistory);
        _assists.Follow(buffer, library.Ready, did.Edited && !did.SteppedHistory);

        PointerAt at = _code.Entity.GetComponent<PointerAt>();
        Vector2 mouse = at.In(UiLayout.Box(_code.Entity));
        var under = at.Held ? null : editor.World is { } world ? world.Hovered : editor.Layout.Under(buffer, mouse);
        if (LinkHover.StartAt is var (posedLine, posedColumn) && editor.Layout.CaretRect is { } posed)
            (under, mouse) = ((posedLine, posedColumn, posed.Position.Y, posed.End.Y), posed.Position);
        _link.Follow(buffer, under is var (line, column, _, _) ? (line, column) : null, delta);
        if (library.Ready is { } known)
            _hover.Follow(buffer, known, _host.NoteAt, !_popup.Open && !_usages.Open && !did.Edited ? under : null, mouse, delta, _link, _host.Analysis.Landed);
    }

    /// <summary>The popups and the strip; <paramref name="splits"/> while there is room for another view.</summary>
    public void Draw(bool splits)
    {
        TextEditor editor = _editor.GetComponent<TextEditor>();
        Rect2? caret = editor.Layout.CaretRect;
        _hover.Draw(); _assists.Draw(caret, editor.Buffer); _popup.Draw(caret, _assists.Hint); _usages.Draw(caret);
        _strip.Draw(splits);
    }

    public void Dispose()
    {
        _link.Forget();
        TextEditors.Delete(_editor);
        _strip.Dispose();
        _find.Dispose();
        UiLayout.DeleteSubtree(_column.Entity);
    }
}
