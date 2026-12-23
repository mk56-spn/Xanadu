using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The completion list under the caret. It opens when typing leaves the caret
/// after a dot or in a word it has something for, narrows as you type, and closes when the
/// caret leaves that spot or on Esc (until the spot changes). Up/Down choose,
/// Tab/Enter or a click take the choice.
/// </summary>
internal sealed class CompletionPopup(IRectCanvas canvas, Handle item, Rect2 bounds)
{
    private const int Shown = 10;
    private const float Row = 22;
    private const float Width = 460;
    private const int TextSize = 13;

    internal static readonly Color Back = UiRole.Raised;
    internal static readonly Color Border = UiRole.Edge;
    internal static readonly Color Chosen = UiRole.Selected;

    private readonly IRectCanvas _canvas = canvas;
    private readonly Handle _item = item;
    /// <summary>The code's area: the box stays inside it. Follows the editor when it is resized.</summary>
    public Rect2 Bounds { get; set; } = bounds;
    private List<Completion> _items = [];
    private int _selected;
    private int _first;
    private Rect2 _box;

    /// <summary>The (line, column) it was closed at with Esc; it stays shut there.</summary>
    private (int Line, int Start)? _dismissed;
    private bool _forced;

    public bool Open { get; private set; }

    /// <summary>Ctrl+Space: opens the completion list at the caret on the next follow, even if dismissed.</summary>
    public void RequestOpen()
    {
        _dismissed = null;
        _forced = true;
    }

    /// <summary>The stack's other files: their names complete too.</summary>
    public Func<System.Collections.Generic.IEnumerable<string>>? Elsewhere { get; set; }

    /// <summary>The names of the shown text: in a frame list they are offered, not the old library.</summary>
    public CaretNames? Names
    {
        private get;
        set => (field, _frames) = (value, value is null ? null : new FrameProposals(value));
    }

    private FrameProposals? _frames;

    /// <summary>Where the typed part starts: what a choice replaces up to the caret.</summary>
    public int Start { get; private set; }

    /// <summary>Follows the caret: opens after an edit when there is something to offer, closes when there isn't.</summary>
    private (TextBuffer?, int, int, int, SlangCompletions?, int) _requested;

    public void Follow(TextBuffer buffer, SlangCompletions completions, bool edited)
    {
        bool force = _forced;
        _forced = false;
        _completions = completions;
        if (StartTemplate is { } named)
        {
            StartTemplate = null;
            string line = buffer.Lines[buffer.Line];
            buffer.Place(buffer.Line, line.Length);
            buffer.Insert("\n" + line[..TextIndent.Of(line)] + named);
            TakeTemplateKey(buffer, Key.Tab, shift: false, ctrl: false, alt: false);
        }

        // A template's field is selected to be typed over: the list waits for the typing.
        if (Template.Active && buffer.HasSelection)
        {
            Open = false;
            return;
        }

        // Shut, with the text, the caret and the completions as last asked: the answer is last frame's, and it stays shut.
        bool frames = Names?.Frames(buffer) == true;
        var requested = (buffer, buffer.Version, buffer.Line, buffer.Column, completions, frames ? Names!.Landed : 0);
        if (!Open && !edited && !force && requested == _requested)
            return;
        _requested = requested;

        bool ask = edited || force;
        List<Completion>? found = frames ? _frames!.At(buffer, ref ask, force, out int start)
            : completions.At(buffer.Lines[buffer.Line][..buffer.Column], StackTexts.With(buffer.Lines, Elsewhere), out start, buffer.Line);
        if (found is null || _dismissed == (buffer.Line, start))
        {
            Open = false;
            if (found is null)
                _dismissed = null;
            return;
        }

        if (!Open && !ask)
            return;

        if (!Open || start != Start)
            _selected = 0;
        Open = true;
        Start = start;
        _items = found;
        _selected = Math.Clamp(_selected, 0, _items.Count - 1);
    }

    public void Move(int by)
    {
        _selected = (_selected + by + _items.Count) % _items.Count;
    }

    public void Dismiss(TextBuffer buffer)
    {
        Open = false;
        _dismissed = (buffer.Line, Start);
    }

    /// <summary>Takes the chosen entry: the typed part becomes its name, a function gets its opening bracket and a namespace its dot.</summary>
    public void Accept(TextBuffer buffer)
    {
        if (!Open)
            return;
        Completion choice = _items[_selected];
        if (choice.Text is { } text)
        {
            // A template (a snippet, a call): written in whole, its fields filled in turn.
            Expand(buffer, Start, text);
            Open = false;
            return;
        }

        string after = choice.Kind switch
        {
            CompletionKind.Function or CompletionKind.Method => "(",
            CompletionKind.Namespace => ".",
            _ => "",
        };
        buffer.Replace(Start, buffer.Column, choice.Name + after);
        Open = false;
    }

    /// <summary>A template's name typed on a new line after the caret's and expanded once completion is ready (<c>--template=for</c>), for verification shots.</summary>
    public static string? StartTemplate { get; set; }

    /// <summary>The template being filled in, once a snippet is written in.</summary>
    public LiveTemplate Template { get; } = new();

    /// <summary>The completions last followed with, for expanding a template's name on Tab while the list is shut.</summary>
    private SlangCompletions? _completions;

    /// <summary>Replaces the line from <paramref name="start"/> to the caret with a template body, indented like the line.</summary>
    private void Expand(TextBuffer buffer, int start, string body)
    {
        string line = buffer.Lines[buffer.Line];
        string indent = line[..TextIndent.Of(line)];
        buffer.Replace(start, buffer.Column, "");
        Template.Insert(buffer, TextTemplate.Expand(body, indent));
    }

    /// <summary>
    /// The template keys while the list is shut: Tab writes in the template named just before the caret, and while one
    /// is being filled in Tab and Shift+Tab move between its fields and Enter or Esc finish it. True when taken.
    /// </summary>
    public bool TakeTemplateKey(TextBuffer buffer, Key key, bool shift, bool ctrl, bool alt)
    {
        if (Open || ctrl || alt)
            return false;
        if (Template.Active)
        {
            if (key == Key.Tab)
                Template.Move(buffer, shift ? -1 : 1);
            else if (key is Key.Enter or Key.KpEnter or Key.Escape && !shift)
                Template.Finish(buffer);
            else
                return false;
            return true;
        }

        if (key != Key.Tab || shift || buffer.HasSelection || _completions is null)
            return false;
        string before = buffer.Lines[buffer.Line][..buffer.Column];
        Completion? named = Names?.Frames(buffer) == true ? _frames!.TemplateAt(buffer, out int start)
            : _completions.At(before, StackTexts.With(buffer.Lines, Elsewhere), out start, buffer.Line)?
                .Find(c => c.Kind == CompletionKind.Snippet && c.Name == before[start..].Trim());
        if (named is not { Text: { } body })
            return false;
        Expand(buffer, start, body);
        Open = false;
        return true;
    }

    /// <summary>Before drawing: the template follows the caret, its current field boxed and the others lit.</summary>
    public void MarkTemplate(TextBuffer buffer, List<TextCell> boxed, List<TextSpan> lit)
    {
        Template.Follow(buffer);
        foreach ((int line, int column, int length, bool current) in Template.Fields)
        {
            if (!current)
                lit.Add(new TextSpan(line, column, length, UiCodeRole.Usage));
            for (int i = 0; current && i < length; i++)
                boxed.Add(new TextCell(line, column + i));
        }
    }

    /// <summary>Takes the entry under a click; true if the click was on the list.</summary>
    public bool Click(TextBuffer buffer, Vector2 point)
    {
        if (!Open || !_box.HasPoint(point))
            return false;
        int row = (int)((point.Y - _box.Position.Y - 2) / Row);
        if (row >= 0 && _first + row < _items.Count)
        {
            _selected = _first + row;
            Accept(buffer);
        }

        return true;
    }

    /// <summary>Draws under the caret, or above it when there's no room below, clear of <paramref name="hint"/>: the call's parameters, shown there too.</summary>
    public void Draw(Rect2? caret, Rect2? hint)
    {
        _canvas.Clear(_item);
        if (!Open || caret is not { } at)
            return;

        int rows = Math.Min(Shown, _items.Count);
        _first = Math.Clamp(_first, Math.Max(0, _selected - rows + 1), _selected);
        float height = rows * Row + 4;
        float y = (hint is { } below && below.Position.Y >= at.Position.Y ? below.End.Y : at.End.Y) + 2;
        if (y + height > Bounds.End.Y)
            y = (hint is { } above && above.Position.Y < at.Position.Y ? above.Position.Y : at.Position.Y) - height - 2;
        float x = Math.Min(at.Position.X, Bounds.End.X - Width);
        _box = new Rect2(x, y, Width, height);

        _canvas.DrawRect(_item, new Rect2(_box.Position - Vector2.One, _box.Size + Vector2.One * 2), Border);
        _canvas.DrawRect(_item, _box, Back);
        for (int r = 0; r < rows; r++)
        {
            Completion entry = _items[_first + r];
            float top = y + 2 + r * Row;
            if (_first + r == _selected)
                _canvas.DrawRect(_item, new Rect2(x, top, Width, Row), Chosen);

            float left = x + 8;
            if (entry.Swatch is { } s)
                _canvas.DrawRect(_item, new Rect2(left, top + 5, 12, 12), new Color(s.X, s.Y, s.Z));
            else
                _canvas.DrawTextMono(_item, new Rect2(left - 4, top, 20, Row), Mark(entry.Kind), UiRole.TextMuted, 11, TextAlign.Left);
            _canvas.DrawTextMono(_item, new Rect2(left + 18, top, Width * 0.5f, Row), entry.Name, UiRole.Text, TextSize, TextAlign.Left);
            _canvas.DrawTextMono(
                _item, new Rect2(x + Width * 0.45f, top, Width * 0.55f - 8, Row), Clip(entry.Detail, 34),
                UiRole.TextMuted, 12, TextAlign.Right);
        }

        if (_items.Count > rows)
        {
            float track = height - 4;
            float thumb = track * rows / _items.Count;
            float offset = (track - thumb) * _first / (_items.Count - rows);
            _canvas.DrawRect(_item, new Rect2(x + Width - 4, y + 2 + offset, 3, thumb), Border);
        }
    }

    private static string Mark(CompletionKind kind) => kind switch
    {
        CompletionKind.Field => "f",
        CompletionKind.Method => "m",
        CompletionKind.Function => "ƒ",
        CompletionKind.Constant => "c",
        CompletionKind.Type => "T",
        CompletionKind.Keyword => "k",
        CompletionKind.Namespace => "n",
        CompletionKind.Variable => "v",
        CompletionKind.Snippet => "s",
        _ => "e",
    };

    private static string Clip(string text, int length) => text.Length > length ? text[..(length - 1)] + "…" : text;
}
