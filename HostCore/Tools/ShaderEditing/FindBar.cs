using System.Globalization;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Ecs.Ui.Tree;
using Xanadu.Ui.Editing;
using KeyCode = MoonWorks.Input.KeyCode;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Find and replace over one view's text, in a bar over the code (Rider's): Ctrl+F opens it on the selection, Ctrl+R
/// with the replace row. Typing finds as it goes, from where the caret was; Enter or F3 steps to the next match,
/// Shift+Enter or Shift+F3 back; Alt+Enter selects every match, a caret at each; Alt+C, Alt+W and Alt+X switch case, whole words and regular expressions; Esc closes
/// it and gives the code the keys. Every match is lit in the code (<see cref="TextEditor.Search"/>).
/// </summary>
internal sealed class FindBar : IDisposable
{
    private enum FindCommand { Case, Word, Regex, Previous, Next, Close, Replace, ReplaceAll, SelectAll }

    private readonly Entity _editor;
    private readonly TextSearch _search = new();
    private readonly IDisposable _presses;
    private readonly UiNode _bar, _replaceRow, _query, _with, _count, _case, _word, _regex;
    private FindCommand? _pressed;
    private bool _queryFocused, _withFocused;
    private string _shownQuery = "";

    /// <summary>Where the caret was when the bar opened: typing finds from there, so each letter refines the same search.</summary>
    private (int Line, int Column) _origin;

    /// <param name="column">The view's column: the bar goes in it at the place it is made, so make it between the tabs and the code.</param>
    /// <param name="editor">The view's text editor.</param>
    public FindBar(UiNode column, Entity editor)
    {
        _editor = editor;
        Button caseButton, wordButton, regexButton;
        Field query, with;
        Label count;
        Row replaceRow;
        _bar = column.Add(new Column(pad: UiMetrics.Space.Xs, gap: UiMetrics.Space.Xs, cross: StackCrossAlignment.Stretch, tone: Tone.Backing, hidden: true)
        {
            new Row(gap: UiMetrics.Space.Xs, cross: StackCrossAlignment.Center)
            {
                (query = new Field("", UiType.Small, height: UiMetrics.Control.Xs, grow: 1, tip: "Find: Enter next, Shift+Enter previous, Esc closes")),
                (caseButton = Toggle("Aa", FindCommand.Case, "Match case (Alt+C)")),
                (wordButton = Toggle("W", FindCommand.Word, "Whole words (Alt+W)")),
                (regexButton = Toggle(".*", FindCommand.Regex, "Regular expression (Alt+X)")),
                (count = new Label("", UiType.Small, ink: Ink.Dim, align: TextAlign.Center, fit: true, width: 96)),
                Toggle("SELECT ALL", FindCommand.SelectAll, "Select every match, a caret at each (Alt+Enter)"),
                Toggle("PREV", FindCommand.Previous, "Previous match (Shift+Enter, Shift+F3)"),
                Toggle("NEXT", FindCommand.Next, "Next match (Enter, F3)"),
                Toggle("×", FindCommand.Close, "Close (Esc)"),
            },
            (replaceRow = new Row(gap: UiMetrics.Space.Xs, cross: StackCrossAlignment.Center, hidden: true)
            {
                (with = new Field("", UiType.Small, height: UiMetrics.Control.Xs, grow: 1, tip: "Replace with; a regular expression's groups go in as $1, $2…")),
                Toggle("REPLACE", FindCommand.Replace, "Replace the selected match and go to the next"),
                Toggle("ALL", FindCommand.ReplaceAll, "Replace every match"),
            }),
        }).Node;
        (_query, _with, _count, _replaceRow) = (query.Node, with.Node, count.Node, replaceRow.Node);
        (_case, _word, _regex) = (caseButton.Node, wordButton.Node, regexButton.Node);
        _presses = UiCommandEvents.OnPressed<FindCommand>(editor.Store, (command, press, _) =>
        {
            if (press.Owner == _editor)
                _pressed = command;
        });
    }

    private Button Toggle(string label, FindCommand command, string tip) =>
        new(label, UiType.Small, cmd: UiCommand.Of(command, owner: _editor), tip: tip, height: UiMetrics.Control.Xs);

    /// <summary>Opens the first view's bar on this text (<c>--find</c>), for verification shots; <see cref="StartReplace"/> fills the replace row.</summary>
    public static string? StartQuery { get; set; }
    public static string? StartReplace { get; set; }

    /// <summary>With <see cref="StartQuery"/>: every match selected at once (<c>--carets</c>).</summary>
    public static bool StartCarets { get; set; }

    public bool Open => !UiLayout.IsHidden(_bar.Entity);

    /// <summary>Opens the bar (with the replace row when <paramref name="replace"/>) on the selection, the find field taking the keys.</summary>
    public void Show(bool replace)
    {
        TextBuffer buffer = Buffer;
        if (buffer.HasSelection && buffer.Selection.Start.Line == buffer.Selection.End.Line)
            Query = buffer.SelectedText;
        _origin = buffer.HasSelection ? buffer.Selection.Start : (buffer.Line, buffer.Column);
        _bar.Hidden(false);
        _replaceRow.Hidden(!replace);
        _editor.GetComponent<TextEditor>().Search = _search;
        _shownQuery = "";
        FocusField(_query);
    }

    public void Close()
    {
        _bar.Hidden(true);
        _editor.GetComponent<TextEditor>().Search = null;
        _editor.AddTag<TextEditorFocused>();
    }

    private TextBuffer Buffer => _editor.GetComponent<TextEditor>().Buffer;

    private string Query
    {
        get => _query.Entity.GetComponent<TextField>().Value;
        set => _query.Entity.GetComponent<TextField>().Value = value;
    }

    /// <summary>After the UI's systems: the keys that open, step and close it, its buttons, and the search following what is typed.</summary>
    public void Update(MoonWorks.Input.Inputs? inputs)
    {
        bool codeKeys = _editor.Tags.Has<TextEditorFocused>();
        bool queryKeys = _query.Entity.Tags.Has<TextFieldFocused>(), withKeys = _with.Entity.Tags.Has<TextFieldFocused>();
        if (StartQuery is { } start && codeKeys)
        {
            StartQuery = null;
            Show(replace: StartReplace is not null);
            Query = start;
            _with.Entity.GetComponent<TextField>().Value = StartReplace ?? "";
            if (StartCarets)
                SelectAll();
        }

        bool ours = codeKeys || queryKeys || withKeys || _queryFocused || _withFocused;
        if (inputs?.Keyboard is { } keys && ours)
            Keys(keys, codeKeys);
        (_queryFocused, _withFocused) = (_query.Entity.Tags.Has<TextFieldFocused>(), _with.Entity.Tags.Has<TextFieldFocused>());
        if (!Open)
            return;

        if (_pressed is { } command)
        {
            _pressed = null;
            Do(command);
        }

        TextBuffer buffer = Buffer;
        _search.Query = Query;
        _search.Update(buffer);
        // Typing finds from where the bar opened, so every letter refines the one search.
        if (Query != _shownQuery)
        {
            _shownQuery = Query;
            buffer.Place(_origin.Line, _origin.Column);
            Step(forward: true, here: true);
        }

        _case.Chosen(_search.MatchCase);
        _word.Chosen(_search.WholeWord);
        _regex.Chosen(_search.Regex);
        int selected = _search.Selected(buffer);
        _count.SetText(_search.Error is not null ? "bad pattern"
            : Query.Length == 0 ? ""
            : _search.Matches.Count == 0 ? "no matches"
            : string.Create(CultureInfo.InvariantCulture, $"{(selected >= 0 ? (selected + 1).ToString(CultureInfo.InvariantCulture) : "?")}/{_search.Matches.Count}{(_search.Matches.Count >= TextSearch.Most ? "+" : "")}"));
    }

    private void Keys(MoonWorks.Input.Keyboard keys, bool codeKeys)
    {
        bool ctrl = keys.IsDown(KeyCode.LeftControl) || keys.IsDown(KeyCode.RightControl);
        bool shift = keys.IsDown(KeyCode.LeftShift) || keys.IsDown(KeyCode.RightShift);
        bool alt = keys.IsDown(KeyCode.LeftAlt) || keys.IsDown(KeyCode.RightAlt);
        if (ctrl && !alt && !shift && keys.IsPressed(KeyCode.F))
            Show(replace: false);
        else if (ctrl && !alt && !shift && keys.IsPressed(KeyCode.R))
            Show(replace: true);
        if (!Open)
            return;

        if (keys.IsPressed(KeyCode.Escape))
        {
            Close();
            return;
        }

        if (keys.IsPressed(KeyCode.F3))
            Do(shift ? FindCommand.Previous : FindCommand.Next);
        if (alt && !ctrl && keys.IsPressed(KeyCode.C))
            Do(FindCommand.Case);
        if (alt && !ctrl && keys.IsPressed(KeyCode.W))
            Do(FindCommand.Word);
        if (alt && !ctrl && keys.IsPressed(KeyCode.X))
            Do(FindCommand.Regex);

        // A field lets go of the keys on Enter; the bar takes them back and steps, Rider's way.
        bool enter = keys.IsPressed(KeyCode.Return) || keys.IsPressed(KeyCode.KeypadEnter);
        if (enter && alt && !codeKeys)
            SelectAll();
        else if (enter && !codeKeys && _queryFocused)
        {
            Do(shift ? FindCommand.Previous : FindCommand.Next);
            FocusField(_query);
        }
        else if (enter && !codeKeys && _withFocused)
        {
            Do(FindCommand.Replace);
            FocusField(_with);
        }
    }

    private void Do(FindCommand command)
    {
        switch (command)
        {
            case FindCommand.Case: _search.MatchCase = !_search.MatchCase; _shownQuery = ""; break;
            case FindCommand.Word: _search.WholeWord = !_search.WholeWord; _shownQuery = ""; break;
            case FindCommand.Regex: _search.Regex = !_search.Regex; _shownQuery = ""; break;
            case FindCommand.Next: Step(forward: true); break;
            case FindCommand.Previous: Step(forward: false); break;
            case FindCommand.Close: Close(); break;
            case FindCommand.Replace: Replace(all: false); break;
            case FindCommand.ReplaceAll: Replace(all: true); break;
            case FindCommand.SelectAll: SelectAll(); break;
        }
    }

    private void Step(bool forward, bool here = false)
    {
        TextBuffer buffer = Buffer;
        _search.Query = Query;
        _search.Update(buffer);
        if (_search.Step(buffer, forward, here) is not (>= 0 and int index))
            return;
        _search.Select(buffer, index);
        _editor.GetComponent<TextEditor>().Layout.Reveal(buffer, buffer.Line);
        _origin = buffer.Selection.Start;
        _shownQuery = Query;
    }

    /// <summary>Every match selected, a caret at each, and the bar closed so typing goes to them all.</summary>
    private void SelectAll()
    {
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        TextBuffer buffer = editor.Buffer;
        _search.Query = Query;
        if (_search.Update(buffer) is not { Count: > 0 } matches)
            return;
        editor.Carets.Clear();
        _search.Select(buffer, 0);
        for (int i = 1; i < matches.Count; i++)
            editor.Carets.Toggle(buffer, matches[i].Line, matches[i].Column + matches[i].Length, matches[i].Start);
        Close();
    }

    /// <summary>Replaces the selected match (or every one) as one undo step.</summary>
    private void Replace(bool all)
    {
        ref TextEditor editor = ref _editor.GetComponent<TextEditor>();
        if (editor.ReadOnly)
            return;
        string with = _with.Entity.GetComponent<TextField>().Value;
        editor.History.Hold();
        if (all)
            _search.ReplaceAll(editor.Buffer, with);
        else
            _search.ReplaceSelected(editor.Buffer, with);
        editor.History.LetGo();
        editor.Layout.Reveal(editor.Buffer, editor.Buffer.Line);
        _origin = editor.Buffer.HasSelection ? editor.Buffer.Selection.Start : (editor.Buffer.Line, editor.Buffer.Column);
        _shownQuery = Query;
    }

    /// <summary>A field takes the keys from the code, which would otherwise claim what is typed.</summary>
    private void FocusField(UiNode field)
    {
        _editor.RemoveTag<TextEditorFocused>();
        field.Entity.AddTag<TextFieldFocused>();
    }

    public void Dispose() => _presses.Dispose();
}
