using System.Collections.Generic;
using System.IO;
using System.Linq;
using Friflo.Engine.ECS;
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
/// (Ctrl+B, Ctrl+click), read-only until the first try at an edit is answered yes. A session has one group, or two side
/// by side; the texts are the session's, so a file open in both is one text.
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
    private readonly FindBar _find;

    /// <summary>The open texts, in the order they were opened beside each other: the shader's files, library modules, generated texts.</summary>
    private readonly List<Tab> _tabs = [];
    private int _open;

    /// <summary>The shader's text shown last here.</summary>
    private Tab _main;
    private LibraryPlace? _goTo;

    /// <param name="row">The row of groups it is a column of.</param>
    /// <param name="parent">The canvas item its code and boxes draw under.</param>
    /// <param name="alone">Whether its tab strip shows with only the shader's own tab (and offers SPLIT and CLOSE).</param>
    public EditorGroup(ShaderCodeEditor session, EntityStore entities, UiNode row, Handle parent, Tab first, SlangHints hints,
        SlangColours colours, bool alone, bool closes)
    {
        _session = session;
        _column = row.Column().Grow().Cross(StackCrossAlignment.Stretch);
        _strip = new EditorTabs(entities, _column, alone, closes);
        UiNode find = _column.Column().Cross(StackCrossAlignment.Stretch);
        _code = _column.Column().Grow().With(new PointerAt());
        _editor = TextEditors.Create(_code, parent, first.Buffer.Text);
        _find = new FindBar(find, _editor);
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        editor.Buffer = first.Buffer;
        editor.History = first.History;
        _tabs.Add(first);
        _main = first;

        // Made after the code, so the boxes draw over it; the list over a hover box.
        Rect2 code = UiLayout.Box(_code.Entity);
        IRectCanvas canvas = HostPlatform.NewCanvas();
        _hover = new HoverPopup(canvas, Child(parent), code) { Elsewhere = Others };
        _popup = new CompletionPopup(canvas, Child(parent), code) { Elsewhere = Others };
        _usages = new UsagesPopup(canvas, Child(parent), code);
        _host = new SlangEditorHost(hints, colours, _popup, _usages) {
            Ide = new SlangIdeActions(Save, GoElsewhere, _session.RecordJump, _session.NextProblem, SwitchTab, CloseCurrentTab, _session.Navigate,
                buffer => _usages.OpenAt(_session.FileTabs, Shown, buffer), JumpToUsage),
            Elsewhere = Others,
            EntryColours = ShaderStack.Roles.SelectMany(role => ShaderStack.Entries(role).Select(name => (name, role)))
                .ToDictionary(entry => entry.name, entry => StackFileLooks.Colour(entry.role)),
        };
        CodeMenu.Attach(_editor, _host, Focus, session.FixAtCaret);
    }

    private static Handle Child(Handle parent)
    {
        Handle item = CanvasServer.Current.CreateItem();
        CanvasServer.Current.SetParent(item, parent);
        return item;
    }

    /// <summary>The stack's files other than the one shown here, for completion and hovers across files.</summary>
    private IEnumerable<string> Others() => _session.OtherFiles(_editor.GetComponent<TextEditor>().Buffer);

    /// <summary>Whether its strip offers SPLIT.</summary>
    public bool Splits { set => _strip.Splits = value; }

    /// <summary>Asks something over the code before it happens.</summary>
    public void Ask(EditorQuestion question) => _strip.Question = question;

    /// <summary>The shader's text shown last here (the one text, or one of the stack's files).</summary>
    public Tab Main => _main;

    /// <summary>Whether a text of the shader is the one shown (not a library module or a generated text).</summary>
    public bool OnMain => IsShaders(Shown);

    private static bool IsShaders(Tab tab) => tab.Path is null && !tab.Generated;

    /// <summary>The text shown now.</summary>
    public Tab Shown => _tabs[_open];

    public UiNode Column => _column;
    public UiNode Code => _code;
    public Entity Editor => _editor;
    public SlangEditorHost Host => _host;
    public TextEditorFrame Did => _editor.GetComponent<TextEditor>().Frame;
    public bool Focused => _editor.Tags.Has<TextEditorFocused>();

    /// <summary>Whether any of its tabs has edits not written to their module.</summary>
    public IEnumerable<Tab> Tabs => _tabs;

    /// <summary>Gives the code the keys.</summary>
    public void Focus() => _editor.AddTag<TextEditorFocused>();

    /// <summary>Switches back to the shader's own code tab (leaving a generated tab such as SPIR-V).</summary>
    public void ShowMain() => OpenFile(_main);

    private bool SwitchTab(int delta) { if (_tabs.Count <= 1) return false; Show((_open + delta + _tabs.Count) % _tabs.Count); return true; }

    private bool CloseCurrentTab() { if (_tabs.Count <= 1) return false; Close(_open); return true; }

    private bool GoElsewhere(TextBuffer buffer)
    {
        if (_session.GoToStackFile(this, buffer)) return true;
        if (_session.Library.Find(buffer) is not { } found) return false;
        _session.RecordJump(); _goTo = found; return true;
    }

    private void JumpToUsage(UsageEntry entry)
    {
        _session.RecordJump();
        if (entry.Tab != Shown) OpenFile(entry.Tab);
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        editor.Buffer.Place(entry.Line, entry.Column);
        editor.Layout.Scroll = Math.Max(0, entry.Line - editor.Layout.VisibleRows / 3);
    }

    /// <summary>Shows a text of the shader: its tab if open here, else a new one beside the shown tab.</summary>
    public void OpenFile(Tab tab)
    {
        int index = _tabs.IndexOf(tab);
        if (index < 0)
        {
            index = _open + 1;
            _tabs.Insert(index, tab);
        }

        Show(index);
    }

    /// <summary>A file left the stack: its tab closes here, <paramref name="instead"/> opening when it was the only tab.</summary>
    public void Drop(Tab gone, Tab instead)
    {
        if (_tabs.IndexOf(gone) is not (>= 0 and int index))
            return;
        if (_tabs.Count == 1)
            OpenFile(instead);
        Remove(_tabs.IndexOf(gone));
        if (_main == gone)
            _main = _tabs.FirstOrDefault(IsShaders) ?? instead;
    }

    /// <summary>The session took its texts back for others (the docs' next step): one tab stays, on <paramref name="tab"/>.</summary>
    public void Reset(Tab tab)
    {
        Leave();
        _tabs.Clear();
        _tabs.Add(tab);
        _open = 0;
        _main = tab;
        Load(tab);
    }

    /// <summary>Opens a library module in its tab (made the first time), the caret on the place, its line a third of the way down.</summary>
    private void Open(LibraryPlace place)
    {
        int index = _tabs.FindIndex(tab => tab.Path == place.Path);
        if (index < 0)
        {
            string? text = SlangShaders.LibraryModules().FirstOrDefault(m => m.Path == place.Path).Text;
            if (text is null)
                return;
            var buffer = new TextBuffer();
            buffer.Load(text);
            string label = Path.GetRelativePath(SlangShaders.LibraryPath ?? "", place.Path).Replace('\\', '/');
            _tabs.Add(new Tab(label, place.Path, buffer, new TextHistory(buffer), text));
            index = _tabs.Count - 1;
        }

        Show(index);
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        editor.Buffer.Place(place.Line, place.Column);
        editor.Layout.Scroll = Math.Max(0, place.Line - editor.Layout.VisibleRows / 3);
    }

    /// <summary>
    /// Shows a text the IDE made (<see cref="Tab.Generated"/>) in its tab named <paramref name="label"/>, made the first
    /// time; <paramref name="open"/> false only puts the new text in a tab already there, keeping its scroll.
    /// </summary>
    public void ShowGenerated(string label, string text, bool open)
    {
        int index = _tabs.FindIndex(tab => tab.Generated && tab.Label == label);
        if (index < 0)
        {
            if (!open)
                return;
            var buffer = new TextBuffer();
            buffer.Load(text);
            _tabs.Add(new Tab(label, null, buffer, new TextHistory(buffer), text) { Generated = true, ReadOnly = true });
            index = _tabs.Count - 1;
        }
        else if (_tabs[index].Buffer.Text != text)
        {
            int line = _tabs[index].Buffer.Line;
            _tabs[index].Buffer.Load(text);
            _tabs[index].Buffer.Place(Math.Min(line, _tabs[index].Buffer.Lines.Count - 1), 0);
        }

        if (open)
            Show(index);
    }

    /// <summary>Whether a generated tab named <paramref name="label"/> is open here.</summary>
    public bool HasGenerated(string label) => _tabs.Exists(tab => tab.Generated && tab.Label == label);

    /// <summary>Puts a tab's text in the editor, keeping where the last one was scrolled to.</summary>
    private void Show(int index)
    {
        if (IsShaders(_tabs[index]))
            _main = _tabs[index];
        if (index == _open)
            return;
        Leave();
        _open = index;
        Load(_tabs[index]);
    }

    private void Leave()
    {
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        _popup.Dismiss(editor.Buffer); _usages.Dismiss();
        _tabs[_open].Scroll = editor.Layout.Scroll;
    }

    /// <summary>Puts a text in the editor.</summary>
    private void Load(Tab tab)
    {
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        editor.Buffer = tab.Buffer;
        editor.History = tab.History;
        editor.Layout.Scroll = tab.Scroll;
        editor.ReadOnly = tab.ReadOnly;
        editor.Dragging = false;
        _host.ReadOnly = tab.ReadOnly;
        _host.Forget();
    }

    private void Close(int index)
    {
        if (_tabs.Count <= 1 || index < 0 || index >= _tabs.Count) return;
        Tab tab = _tabs[index];
        if (tab.Dirty) _strip.Question = new EditorQuestion($"Close {tab.Label}?", "Its unsaved changes will be lost.", "DISCARD", () => Remove(_tabs.IndexOf(tab)));
        else Remove(index);
    }

    /// <summary>Takes a tab away; when it was shown, the one before it (or after, for the first) shows.</summary>
    private void Remove(int index)
    {
        if (index < 0 || _tabs.Count <= 1)
            return;
        if (_open == index)
        {
            Leave();
            _tabs.RemoveAt(index);
            _open = Math.Max(0, index - 1);
            if (IsShaders(_tabs[_open]))
                _main = _tabs[_open];
            Load(_tabs[_open]);
        }
        else
        {
            _tabs.RemoveAt(index);
            if (_open > index)
                _open--;
        }

        if (!_tabs.Contains(_main) && _tabs.FirstOrDefault(IsShaders) is { } other)
            _main = other;
    }

    /// <summary>Ctrl+S: a library tab writes its module and the shader compiles again; the shader's own goes to the session's owner.</summary>
    private void Save()
    {
        Tab tab = _tabs[_open];
        if (tab.Generated)
            return;
        if (tab.Path is null)
            _session.SaveShader();
        else if (tab.Dirty)
            _session.SaveModule(tab);
    }

    /// <summary>An edit was tried on a read-only library tab: ask whether to allow it.</summary>
    private void AskToEdit()
    {
        Tab tab = _tabs[_open];
        _strip.Question = new EditorQuestion(
            $"Edit {tab.Label}?", "It is the shared library: every shader that imports it changes.", "EDIT ANYWAY", () =>
            {
                tab.ReadOnly = false;
                if (_tabs[_open] == tab)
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

    public void Follow()
    {
        Rect2 code = UiLayout.Box(_code.Entity);
        _hover.Bounds = _popup.Bounds = _usages.Bounds = _strip.Code = code;
    }

    /// <summary>
    /// After the UI's systems: answers its question (true while one is open), opens what was gone to, and takes its tab
    /// presses. <paramref name="split"/> and <paramref name="close"/> say whether SPLIT or CLOSE was pressed.
    /// </summary>
    public bool Answer(MoonWorks.Input.Inputs? inputs, out bool split, out bool close)
    {
        (split, close) = (false, false);
        _find.Update(inputs);
        bool asking = _strip.Answer(inputs, Focus);
        if (!asking && Did.Refused && _tabs[_open].ReadOnly && !_tabs[_open].Generated)
            AskToEdit();
        if (_goTo is { } place)
        {
            _goTo = null;
            Open(place);
        }

        if (asking || _strip.TakeTab() is not { } tab)
            return asking;
        if (tab.Tab == EditorTabs.SplitTab)
            split = true;
        else if (tab.Tab == EditorTabs.CloseGroup)
            close = true;
        else if (tab.Close)
            Close(tab.Tab);
        else
            Show(tab.Tab);
        Focus();
        return false;
    }

    /// <summary>Completion and the hover box follow the text and the pointer; <paramref name="quietFor"/> is how long typing has rested.</summary>
    public void FollowPopups(EditorLibrary library, float delta)
    {
        TextEditor editor = _editor.GetComponent<TextEditor>();
        TextBuffer buffer = editor.Buffer;
        TextEditorFrame did = editor.Frame;
        _host.Problems = OnMain ? Main.Problems : [];
        _host.ColourConversions = OnMain ? Main.Conversions : [];
        if (did.SteppedHistory) { _popup.Dismiss(buffer); _usages.Dismiss(); _host.StopRename(); }
        if (UsagesPopup.StartOpen && PreviewHandles.StartCaret is null) { UsagesPopup.StartOpen = false; _host.ShowUsages(buffer); }
        _usages.Follow(buffer);
        if (_host.IsRenaming && _popup.Open) _popup.Dismiss(buffer);
        else if (!_host.IsRenaming && !_usages.Open && library.Ready is { } offered) _popup.Follow(buffer, offered, edited: did.Edited && !did.SteppedHistory);

        PointerAt at = _code.Entity.GetComponent<PointerAt>();
        Vector2 mouse = at.In(UiLayout.Box(_code.Entity));
        if (library.Ready is { } known)
            _hover.Follow(buffer, known, _host.FadedAt, !_popup.Open && !_usages.Open && !at.Held && !did.Edited ? editor.Layout.Under(buffer, mouse) : null, mouse, delta);
    }

    public void Draw()
    {
        Rect2? caret = _editor.GetComponent<TextEditor>().Layout.CaretRect;
        _hover.Draw(); _popup.Draw(caret); _usages.Draw(caret);
        _strip.Draw([.. _tabs.Select(tab => new TabLook(tab.Label, tab.Dirty, tab.ReadOnly, _tabs.Count > 1, tab.Generated))], _open);
    }

    public void Dispose()
    {
        TextEditors.Delete(_editor);
        _strip.Dispose();
        _find.Dispose();
        UiLayout.DeleteSubtree(_column.Entity);
    }
}
