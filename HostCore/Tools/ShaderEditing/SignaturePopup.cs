using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Signature help: while the caret is inside a call's brackets, a box above the call shows what it calls, every
/// overload (<see cref="SlangSignatures"/>), the parameter the caret is in lit in those that still fit the arguments
/// and the rest faded. A <c>(</c> put in (typed, or by completion) opens it, so does Ctrl+P; it closes on Esc and when
/// the caret leaves the call it opened for. The completion list keeps clear of it, and keeps the keys.
/// </summary>
internal sealed class SignaturePopup(IRectCanvas canvas, Handle item, Rect2 bounds)
{
    private const int Shown = 8;
    private const float Row = 20;
    private const float Pad = 6;
    private const int TextSize = 13;

    /// <summary>How many lines round the caret a call is looked for in.</summary>
    private const int Window = 40;

    private static readonly Color Lit = UiRole.Accent;

    private readonly float _charWidth = UiTextMetrics.MonoCharWidth(TextSize);

    /// <summary>The code's area: the box stays inside it. Follows the editor when it is resized.</summary>
    public Rect2 Bounds { get; set; } = bounds;

    /// <summary>What a frame list's calls are read from.</summary>
    public required CaretNames Names { private get; init; }

    /// <summary>The stack's other files: their functions are called too.</summary>
    public Func<IEnumerable<string>>? Elsewhere { get; init; }

    private bool _wanted;
    private (int Line, int Column)? _home;
    private (TextBuffer Buffer, int Version, int Line, int Column)? _seen;
    private CallAtCaret _call;
    private List<SignatureLine> _lines = [];

    public bool Open => _home is not null && _lines.Count > 0;

    /// <summary>Where it was last drawn; null while it isn't.</summary>
    public Rect2? Box { get; private set; }

    /// <summary>Ctrl+P: opens on the call at the caret, if there is one.</summary>
    public void Request() => (_wanted, _seen) = (true, null);

    public void Dismiss() => (_wanted, _home, _lines) = (false, null, []);

    /// <summary>
    /// Once a frame: a <c>(</c> just put in before the caret asks for it; while asked or open it follows the call at the
    /// caret, those inside it too, closing once the caret is out of the call it opened for. <paramref name="blocked"/> (a rename) keeps it shut.
    /// </summary>
    public void Follow(TextBuffer buffer, SlangCompletions? completions, bool edited, bool blocked)
    {
        bool frames = Names.Frames(buffer);
        if (blocked || (completions is null && !frames))
        {
            Dismiss();
            return;
        }

        if (edited && buffer.Column > 0 && buffer.Lines[buffer.Line][buffer.Column - 1] == '(')
            Request();
        if (!_wanted && _home is null || _seen == (buffer, buffer.Version, buffer.Line, buffer.Column))
            return;
        // A frame list's calls are known once the text as it is now has been read, a few frames from now.
        global::XSlang.Names? names = frames ? Names.For(buffer) : null;
        if (frames && names is null)
        {
            _seen = null;
            return;
        }

        _seen = (buffer, buffer.Version, buffer.Line, buffer.Column);

        int from = Math.Max(0, buffer.Line - Window);
        IReadOnlyList<string> near = [.. buffer.Lines.Skip(from).Take(buffer.Line - from + Window)];
        bool within = _home is { } home && home.Line >= from
            && SlangSignatures.Inside(near, home.Line - from, home.Column, buffer.Line - from, buffer.Column);
        if (!within && !_wanted || SlangSignatures.CallAt(near, buffer.Line - from, buffer.Column) is not { } call)
        {
            Dismiss();
            return;
        }

        call = call with { NameLine = call.NameLine + from, OpenLine = call.OpenLine + from };
        string text = buffer.Lines[call.NameLine];
        List<Completion>? described = names is not null ? FrameCompletions.DescribeAt(names, text, call.NameLine, call.NameColumn)
            : completions!.Describe(text, call.NameColumn, StackTexts.With(buffer.Lines, Elsewhere), out _);
        List<SignatureLine> lines = SlangSignatures.Lines(described ?? [], call);
        _wanted = false;
        // Inside a call it knows nothing of (a float3's brackets) what is round it stays up.
        if (lines.Count == 0 && within)
            return;
        if (!within)
            _home = (call.OpenLine, call.OpenColumn);
        (_call, _lines) = (call, lines);
        if (_lines.Count == 0)
            Dismiss();
    }

    /// <summary>Draws above the line the call opens on, starting at its name (under the caret when there is no room above).</summary>
    public void Draw(Rect2? caret, int caretLine, int caretColumn)
    {
        canvas.Clear(item);
        Box = null;
        if (!Open || caret is not { } at)
            return;
        int rows = Math.Min(Shown, _lines.Count);
        float width = Math.Min(Bounds.Size.X - 8, _lines.Take(rows).Max(l => l.Label.Length) * _charWidth + Pad * 2);
        float height = rows * Row + Pad;
        float lineHeight = at.Size.Y;
        float top = at.Position.Y - (caretLine - _call.OpenLine) * lineHeight;
        float y = top - height - 2;
        if (y < Bounds.Position.Y)
            y = at.End.Y + 2;
        float x = _call.NameLine == caretLine ? at.Position.X - (caretColumn - _call.NameColumn) * _charWidth : at.Position.X;
        x = Math.Clamp(x - Pad, Bounds.Position.X + 4, Math.Max(Bounds.Position.X + 4, Bounds.End.X - width - 4));
        var box = new Rect2(x, y, width, height);
        Box = box;
        canvas.DrawRect(item, new Rect2(box.Position - Vector2.One, box.Size + Vector2.One * 2), CompletionPopup.Border);
        canvas.DrawRect(item, box, CompletionPopup.Back);

        int fit = Math.Max(1, (int)((width - Pad * 2) / _charWidth));
        for (int r = 0; r < rows; r++)
        {
            SignatureLine line = _lines[r];
            float rowTop = y + Pad / 2 + r * Row;
            Color ink = line.Fits ? UiRole.Text : UiRole.TextMuted;
            string label = line.Label.Length > fit ? line.Label[..Math.Max(0, fit - 1)] + "…" : line.Label;
            if (line.Lit is not { } span || span.End > label.Length)
            {
                canvas.DrawTextMono(item, new Rect2(x + Pad, rowTop, width - Pad * 2, Row), label, ink, TextSize, TextAlign.Left);
                continue;
            }

            // The parameter the caret is in, lit, between what comes before and after it.
            float left = x + Pad;
            canvas.DrawTextMono(item, new Rect2(left, rowTop, span.Start * _charWidth + 1, Row), label[..span.Start], ink, TextSize, TextAlign.Left);
            float litLeft = left + span.Start * _charWidth, litWidth = (span.End - span.Start) * _charWidth;
            canvas.DrawRect(item, new Rect2(litLeft - 1, rowTop + Row - 3, litWidth + 2, 2), Lit);
            canvas.DrawTextMono(item, new Rect2(litLeft, rowTop, litWidth + 1, Row), label[span.Start..span.End], Lit, TextSize, TextAlign.Left);
            canvas.DrawTextMono(item, new Rect2(left + span.End * _charWidth, rowTop, (label.Length - span.End) * _charWidth + 1, Row),
                label[span.End..], ink, TextSize, TextAlign.Left);
        }
    }
}
