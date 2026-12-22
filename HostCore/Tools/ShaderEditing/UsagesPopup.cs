using Friflo.Engine.ECS;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>One entry in the list: where it goes, its file's name, its line's text, whether it is the declaration, and whether it is certain to be this name's.</summary>
internal readonly record struct UsageEntry(CodePlace At, string Label, string Preview, bool IsDeclaration, bool Sure = true);

/// <summary>
/// Rider-style Show Usages popup under the caret: lists every usage (and declaration) of a symbol
/// across the project's files, or the declarations a name may mean. Up/Down choose, Enter/Tab or click jumps to the selected place, Esc or
/// an outside click closes it.
/// </summary>
internal sealed class UsagesPopup(IRectCanvas canvas, Handle item, Rect2 bounds)
{
    private const int Shown = 10;
    private const float Header = 22;
    private const float Row = 22;
    private const float MaxWidth = 680;
    private const int TextSize = 13;

    private static readonly Color Chosen = new("#24335f");
    private static readonly Color HeaderText = new("#82aaff");

    private readonly IRectCanvas _canvas = canvas;
    private readonly Handle _item = item;
    private readonly float _charWidth = UiTextMetrics.MonoCharWidth(TextSize);

    /// <summary>The code's area: the box stays inside it. Follows the editor when it is resized.</summary>
    public Rect2 Bounds { get; set; } = bounds;

    private string _title = "", _kind = "";
    private List<UsageEntry> _items = [];
    private bool _multiFile;
    private int _selected;
    private int _first;
    private Rect2 _box;
    private (TextBuffer Buffer, int Version, int Line, int Column)? _origin;

    /// <summary>Opens the Show Usages popup at the initial caret (<c>--usages</c>), for verification shots.</summary>
    public static bool StartOpen { get; set; }

    public bool Open { get; private set; }

    /// <summary>Opens the popup with <paramref name="items"/> under <paramref name="title"/>, each counted as a <paramref name="kind"/>.</summary>
    public void Show(string title, string kind, List<UsageEntry> items, TextBuffer origin)
    {
        if (items.Count == 0)
        {
            Dismiss();
            return;
        }

        (_title, _kind) = (title, kind);
        _items = items;
        _multiFile = items.Select(e => e.Label).Distinct().Count() > 1;
        // Prefer the first usage that isn't where the caret already sits, so Ctrl+Alt+F7 + Enter jumps right away.
        int other = items.FindIndex(e => e.At.Text.IsNull || Texts.Buffer(e.At.Text) != origin || e.At.Line != origin.Line);
        _selected = other >= 0 ? other : 0;
        _first = 0;
        _origin = (origin, origin.Version, origin.Line, origin.Column);
        Open = true;
    }

    public void Move(int by)
    {
        if (_items.Count == 0)
            return;
        _selected = (_selected + by + _items.Count) % _items.Count;
    }

    public UsageEntry? Accept()
    {
        if (!Open || _items.Count == 0)
            return null;
        UsageEntry picked = _items[_selected];
        Dismiss();
        return picked;
    }

    public void Dismiss()
    {
        Open = false;
        _origin = null;
    }

    /// <summary>Closes the popup if the buffer was edited or the caret moved away.</summary>
    public void Follow(TextBuffer buffer)
    {
        if (Open && _origin is { } o && (o.Buffer != buffer || o.Version != buffer.Version || o.Line != buffer.Line || o.Column != buffer.Column))
            Dismiss();
    }

    /// <summary>Handles a pointer press: jumps when on a row, closes when outside.</summary>
    public bool Click(Vector2 point, out UsageEntry? picked)
    {
        picked = null;
        if (!Open)
            return false;
        if (!_box.HasPoint(point))
        {
            Dismiss();
            return false;
        }

        float rowsTop = _box.Position.Y + Header + 3;
        int row = (int)((point.Y - rowsTop) / Row);
        if (row >= 0 && _first + row < _items.Count)
        {
            _selected = _first + row;
            picked = Accept();
        }

        return true;
    }

    /// <summary>Draws under the caret (above it when there is no room below).</summary>
    public void Draw(Rect2? caret)
    {
        _canvas.Clear(_item);
        if (!Open || caret is not { } at || _items.Count == 0)
            return;

        float width = Math.Clamp(Bounds.Size.X - 8, 260, MaxWidth);
        int rows = Math.Min(Shown, _items.Count);
        _first = Math.Clamp(_first, Math.Max(0, _selected - rows + 1), _selected);
        float height = Header + 3 + rows * Row + 2;
        float y = at.End.Y + 2;
        if (y + height > Bounds.End.Y)
            y = Math.Max(Bounds.Position.Y + 2, at.Position.Y - height - 2);
        float x = Math.Clamp(at.Position.X, Bounds.Position.X + 4, Math.Max(Bounds.Position.X + 4, Bounds.End.X - width - 4));
        _box = new Rect2(x, y, width, height);

        _canvas.DrawRect(_item, new Rect2(_box.Position - Vector2.One, _box.Size + Vector2.One * 2), CompletionPopup.Border);
        _canvas.DrawRect(_item, _box, CompletionPopup.Back);

        int counted = _items.Count(entry => _kind != "usage" || !entry.IsDeclaration);
        string count = string.Create(CultureInfo.InvariantCulture, $"{counted} {_kind}{(counted == 1 ? "" : "s")}");
        _canvas.DrawTextMono(_item, new Rect2(x + 8, y + 1, width - 96, Header), _title, HeaderText, 12, TextAlign.Left);
        _canvas.DrawTextMono(_item, new Rect2(x + width - 92, y + 1, 84, Header), count, UiRole.TextMuted, 11, TextAlign.Right);
        _canvas.DrawRect(_item, new Rect2(x, y + Header + 1, width, 1), CompletionPopup.Border);

        float locWidth = _multiFile ? 210 : 58;
        float previewLeft = x + 22 + locWidth + 8;
        float previewWidth = Math.Max(40, x + width - 10 - previewLeft);
        int maxChars = Math.Max(8, (int)(previewWidth / _charWidth));

        for (int r = 0; r < rows; r++)
        {
            UsageEntry entry = _items[_first + r];
            float top = y + Header + 3 + r * Row;
            if (_first + r == _selected)
                _canvas.DrawRect(_item, new Rect2(x, top, width, Row), Chosen);

            _canvas.DrawTextMono(_item, new Rect2(x + 8, top, 14, Row), entry.IsDeclaration ? "D" : entry.Sure ? "·" : "?",
                entry.IsDeclaration ? HeaderText : UiRole.TextMuted, 11, TextAlign.Left);

            string location = _multiFile
                ? string.Create(CultureInfo.InvariantCulture, $"{ClipStart(entry.Label, 22)}:{entry.At.Line + 1}")
                : string.Create(CultureInfo.InvariantCulture, $"{entry.At.Line + 1}:{entry.At.Column + 1}");
            _canvas.DrawTextMono(_item, new Rect2(x + 22, top, locWidth, Row), location, UiRole.TextMuted, 12, TextAlign.Left);
            _canvas.DrawTextMono(_item, new Rect2(previewLeft, top, previewWidth, Row), Clip(entry.Preview, maxChars), UiRole.Text, TextSize, TextAlign.Left);
        }

        if (_items.Count > rows)
        {
            float track = rows * Row;
            float thumb = Math.Max(14, track * rows / _items.Count);
            float offset = (track - thumb) * _first / (_items.Count - rows);
            _canvas.DrawRect(_item, new Rect2(x + width - 4, y + Header + 3 + offset, 3, thumb), CompletionPopup.Border);
        }
    }

    private static string Clip(string text, int length) => text.Length > length ? text[..(length - 1)] + "…" : text;

    /// <summary>A path cut at its front, so the file's own name stays.</summary>
    private static string ClipStart(string text, int length) => text.Length > length ? "…" + text[^(length - 1)..] : text;
}
