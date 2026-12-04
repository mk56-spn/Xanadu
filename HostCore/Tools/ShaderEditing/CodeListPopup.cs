using System.Collections.Generic;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One row of a <see cref="CodeListPopup"/>: how far in it sits, a mark before it, its name and where or what it is.</summary>
internal readonly record struct CodeListRow(int Depth, string Mark, string Name, string Detail);

/// <summary>
/// A list in a box under the caret, drawn like Show Usages (<see cref="UsagesPopup"/>): a title, then rows that may
/// sit in a step per <see cref="CodeListRow.Depth"/>, one of them chosen. Its owner gives the rows and acts on the
/// keys; the box only shows them, moves the choice and says which row a click landed on. It closes when the text is
/// edited or the caret moves (<see cref="Follow"/>).
/// </summary>
internal sealed class CodeListPopup(IRectCanvas canvas, Handle item, Rect2 bounds)
{
    private const int Shown = 12;
    private const float Header = 22;
    private const float Row = 22;
    private const float MaxWidth = 560;
    private const float Step = 16;
    private const int TextSize = 13;

    private readonly float _charWidth = UiTextMetrics.MonoCharWidth(TextSize);

    /// <summary>The code's area: the box stays inside it. Follows the editor when it is resized.</summary>
    public Rect2 Bounds { get; set; } = bounds;

    private string _title = "", _note = "";
    private IReadOnlyList<CodeListRow> _rows = [];
    private int _first;
    private Rect2 _box;
    private (TextBuffer Buffer, int Version, int Line, int Column)? _origin;

    public bool Open { get; private set; }

    /// <summary>The chosen row.</summary>
    public int Selected { get; private set; }

    /// <summary>Opens with <paramref name="rows"/> under <paramref name="title"/> (<paramref name="note"/> on the right), the first chosen.</summary>
    public void Show(string title, string note, IReadOnlyList<CodeListRow> rows, TextBuffer origin)
    {
        (_title, _note, _first) = (title, note, 0);
        _origin = (origin, origin.Version, origin.Line, origin.Column);
        Rows(rows, 0);
        Open = rows.Count > 0;
    }

    /// <summary>Puts in new rows (a branch opened or closed), <paramref name="selected"/> chosen.</summary>
    public void Rows(IReadOnlyList<CodeListRow> rows, int selected)
    {
        _rows = rows;
        Selected = Math.Clamp(selected, 0, Math.Max(0, rows.Count - 1));
    }

    public void Move(int by)
    {
        if (_rows.Count > 0)
            Selected = Math.Clamp(Selected + by, 0, _rows.Count - 1);
    }

    public void Dismiss()
    {
        Open = false;
        _origin = null;
    }

    /// <summary>Closes the box if the text was edited or the caret moved away.</summary>
    public void Follow(TextBuffer buffer)
    {
        if (Open && _origin is { } o && (o.Buffer != buffer || o.Version != buffer.Version || o.Line != buffer.Line || o.Column != buffer.Column))
            Dismiss();
    }

    /// <summary>
    /// A press: the row it landed on (chosen now), and whether on its mark; null when the box is shut. A press outside
    /// the box closes it and gives row -1.
    /// </summary>
    public (int Row, bool OnMark)? Click(Vector2 point)
    {
        if (!Open)
            return null;
        if (!_box.HasPoint(point))
        {
            Dismiss();
            return (-1, false);
        }

        int row = (int)((point.Y - (_box.Position.Y + Header + 3)) / Row);
        if (row < 0 || _first + row >= _rows.Count)
            return (-1, false);
        Selected = _first + row;
        float mark = _box.Position.X + 8 + _rows[Selected].Depth * Step;
        return (Selected, point.X >= mark && point.X < mark + Step);
    }

    /// <summary>Draws under the caret (above it when there is no room below).</summary>
    public void Draw(Rect2? caret)
    {
        canvas.Clear(item);
        if (!Open || caret is not { } at || _rows.Count == 0)
            return;

        float width = Math.Clamp(Bounds.Size.X - 8, 260, MaxWidth);
        int rows = Math.Min(Shown, _rows.Count);
        _first = Math.Clamp(_first, Math.Max(0, Selected - rows + 1), Selected);
        float height = Header + 3 + rows * Row + 2;
        float y = at.End.Y + 2;
        if (y + height > Bounds.End.Y)
            y = Math.Max(Bounds.Position.Y + 2, at.Position.Y - height - 2);
        float x = Math.Clamp(at.Position.X, Bounds.Position.X + 4, Math.Max(Bounds.Position.X + 4, Bounds.End.X - width - 4));
        _box = new Rect2(x, y, width, height);

        canvas.DrawRect(item, new Rect2(_box.Position - Vector2.One, _box.Size + Vector2.One * 2), CompletionPopup.Border);
        canvas.DrawRect(item, _box, CompletionPopup.Back);
        canvas.DrawTextMono(item, new Rect2(x + 8, y + 1, width - 160, Header), _title, HoverPopup.Signature, 12, TextAlign.Left);
        canvas.DrawTextMono(item, new Rect2(x + width - 156, y + 1, 148, Header), _note, UiRole.TextMuted, 11, TextAlign.Right);
        canvas.DrawRect(item, new Rect2(x, y + Header + 1, width, 1), CompletionPopup.Border);

        for (int r = 0; r < rows; r++)
        {
            CodeListRow row = _rows[_first + r];
            float top = y + Header + 3 + r * Row;
            if (_first + r == Selected)
                canvas.DrawRect(item, new Rect2(x, top, width, Row), CompletionPopup.Chosen);
            float left = x + 8 + row.Depth * Step;
            float detail = Math.Min(200, width * 0.4f);
            canvas.DrawTextMono(item, new Rect2(left, top, Step, Row), row.Mark, HoverPopup.Signature, 12, TextAlign.Left);
            float nameWidth = Math.Max(40, x + width - detail - 12 - (left + Step));
            canvas.DrawTextMono(item, new Rect2(left + Step, top, nameWidth, Row), Clip(row.Name, (int)(nameWidth / _charWidth)), UiRole.Text, TextSize, TextAlign.Left);
            canvas.DrawTextMono(item, new Rect2(x + width - detail - 8, top, detail, Row), Clip(row.Detail, (int)(detail / _charWidth)), UiRole.TextMuted, 12, TextAlign.Right);
        }

        if (_rows.Count > rows)
        {
            float track = rows * Row;
            float thumb = Math.Max(14, track * rows / _rows.Count);
            float offset = (track - thumb) * _first / (_rows.Count - rows);
            canvas.DrawRect(item, new Rect2(x + width - 4, y + Header + 3 + offset, 3, thumb), CompletionPopup.Border);
        }
    }

    private static string Clip(string text, int length) => text.Length > length ? text[..Math.Max(0, length - 1)] + "…" : text;
}
