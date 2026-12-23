using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What a name is, in a box under it, once the pointer has rested on it a
/// moment: a suggestion on it, or why it is faded if it is, its signature (each overload's) and
/// what its <c>///</c> comment says. Goes the moment the pointer leaves the name, a key edits or a button is
/// down, and never shows while the completion list is open.
/// </summary>
internal sealed class HoverPopup(IRectCanvas canvas, Handle item, Rect2 bounds)
{
    private const float Delay = 0.4f;
    private const float MaxWidth = 540;
    private const float Pad = 8;
    private const float Row = 18;
    private const int TextSize = 13;

    internal static readonly Color Signature = UiCodeRole.Type;

    private readonly IRectCanvas _canvas = canvas;
    private readonly Handle _item = item;
    /// <summary>The code's area: the box stays inside it. Follows the editor when it is resized.</summary>
    public Rect2 Bounds { get; set; } = bounds;

    /// <summary>One character's width at <see cref="TextSize"/>.</summary>
    private readonly float _charWidth = UiTextMetrics.MonoCharWidth(TextSize);

    /// <summary>The name the pointer is on (line, where it starts), and how long it has been there.</summary>
    private (int Line, int Start)? _over;
    private float _rested;
    private List<Completion>? _shown;
    private (string Text, Color Colour)? _shownReason;
    private Vector2 _anchor;

    /// <summary>The last answer and what it was asked of: finding one reads all the code, so it isn't asked every frame.</summary>
    private (TextBuffer Buffer, int Line, int Column, int Version, SlangCompletions From, int Read, bool Now)? _requested;
    private List<Completion>? _found;
    private int _start;
    private float _lineHeight;

    /// <summary>The stack's other files: what they declare can be hovered too.</summary>
    public Func<System.Collections.Generic.IEnumerable<string>>? Elsewhere { get; set; }

    /// <summary>
    /// Follows the pointer: <paramref name="under"/> is the code under it (null when it is
    /// off the code, or when the box mustn't show: typing, a press, the completion list).
    /// </summary>
    /// <param name="link">What the name under the pointer means; with Ctrl held the box shows at once.</param>
    /// <param name="read">The readings of the code so far: a new one may know more.</param>
    /// <param name="note">What to say of a place before its signature (a suggestion on it, why it is faded), in its colour; or null.</param>
    public void Follow(
        TextBuffer buffer, SlangCompletions completions, Func<TextBuffer, int, int, (string Text, Color Colour)?> note,
        (int Line, int Column, float Top, float Bottom)? under, Vector2 pointer, float delta, LinkHover link, int read)
    {
        List<Completion>? found = null;
        (string Text, Color Colour)? reason = null;
        (int, int)? over = null;
        if (under is { } at)
        {
            var request = (buffer, at.Line, at.Column, buffer.Version, completions, read, link.Held);
            if (request != _requested)
            {
                _requested = request;
                // What the name means, when the analysis knows; else what the text says of the word.
                if (link.Describe(buffer, at.Line, at.Column) is var (declared, from))
                    (_found, _start) = (declared, from);
                else
                    _found = completions.Describe(buffer.Lines[at.Line], at.Column, StackTexts.With(buffer.Lines, Elsewhere), out _start);
            }

            found = _found;
            int start = _start;
            reason = note(buffer, at.Line, at.Column) ?? link.NoteAt(buffer, at.Line, at.Column);
            if (found is null && reason is not null)
            {
                start = at.Column;
                string text = buffer.Lines[at.Line];
                while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
                    start--;
            }

            if (found is not null || reason is not null)
                over = (at.Line, start);
        }

        if (over != _over)
        {
            _over = over;
            _rested = 0;
            _shown = null;
            _shownReason = null;
            return;
        }

        if (over is null || under is not { } still)
            return;
        _rested += delta;
        if (_shown is null && (_rested >= Delay || link.Held))
        {
            _shown = found ?? [];
            _shownReason = reason;
            _anchor = new Vector2(pointer.X, still.Bottom);
            _lineHeight = still.Bottom - still.Top;
        }
    }

    public void Draw()
    {
        _canvas.Clear(_item);
        if (_shown is null)
            return;

        int fits = (int)((MaxWidth - Pad * 2) / _charWidth);
        var rows = new List<(string Text, Color Colour)>();
        void Doc(string doc)
        {
            rows.Add(("", UiRole.Text));
            foreach (string paragraph in doc.Split('\n'))
            {
                bool code = paragraph.StartsWith("    ", StringComparison.Ordinal);
                foreach (string piece in code ? [paragraph[2..]] : UiTextFit.WrapColumns(paragraph, fits))
                    rows.Add((piece, code ? UiRole.TextDim : UiRole.Text));
            }
        }

        if (_shownReason is ({ } why, var ink))
        {
            foreach (string piece in UiTextFit.WrapColumns(char.ToUpperInvariant(why[0]) + why[1..] + ".", fits))
                rows.Add((piece, ink));
            if (_shown.Count > 0)
                rows.Add(("", UiRole.Text));
        }

        // Overloads sharing one comment list their signatures, then it once; otherwise each signature has its own.
        bool shared = _shown.Count > 0 && _shown.TrueForAll(entry => entry.Doc == _shown[0].Doc);
        for (int e = 0; e < _shown.Count; e++)
        {
            if (e > 0 && !shared)
                rows.Add(("", UiRole.Text));
            foreach (string piece in UiTextFit.WrapColumns(_shown[e].Header, fits, "    "))
                rows.Add((piece, Signature));
            if (_shown[e].Doc is { } doc && (!shared || e == _shown.Count - 1))
                Doc(doc);
        }

        int widest = 0;
        foreach ((string text, _) in rows)
            widest = Math.Max(widest, text.Length);
        float width = Math.Min(MaxWidth, widest * _charWidth + Pad * 2 + 4);
        float height = rows.Count * Row + Pad;
        float x = Math.Clamp(_anchor.X - 12, Bounds.Position.X, Bounds.End.X - width);
        float y = _anchor.Y + 2;
        if (y + height > Bounds.End.Y)
            y = _anchor.Y - _lineHeight - height - 2;
        var box = new Rect2(x, y, width, height);

        _canvas.DrawRect(_item, new Rect2(box.Position - Vector2.One, box.Size + Vector2.One * 2), CompletionPopup.Border);
        _canvas.DrawRect(_item, box, CompletionPopup.Back);
        for (int r = 0; r < rows.Count; r++)
        {
            if (rows[r].Text.Length == 0)
            {
                if (r > 0 && rows[r - 1].Colour == Signature)
                    _canvas.DrawRect(_item, new Rect2(x + Pad, y + Pad / 2 + r * Row + Row / 2, width - Pad * 2, 1), CompletionPopup.Border);
                continue;
            }

            _canvas.DrawTextMono(
                _item, new Rect2(x + Pad - 4, y + Pad / 2 + r * Row, width - Pad, Row), rows[r].Text, rows[r].Colour, TextSize, TextAlign.Left);
        }
    }
}
