using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;
using Xanadu.Ui.Systems;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What shows a name can be followed: with Ctrl held, the one under the pointer is drawn as a link, under a hand, if a click
/// would go somewhere; and the name a jump landed on is lit for a moment. Asked again only when the pointer reaches another
/// character or a reading lands.
/// </summary>
internal sealed class LinkHover(Entity editor, NameTargets targets)
{
    /// <summary>How long the name landed on stays lit.</summary>
    private const float Lit = 0.9f;

    private (TextBuffer Buffer, int Version, int Line, int Column, int Read)? _asked;
    private TextSpan? _link;
    private TextSpan? _flash;
    private TextBuffer? _flashed;
    private float _left;

    private static readonly Color Ink = UiRole.Accent;

    /// <summary>Has the pointer rest on this place with Ctrl held (<c>--link=</c>, for shots; the box shows by the caret).</summary>
    public static (int Line, int Column)? StartAt { get; set; }

    /// <summary>Ctrl is held: the hover box shows at once, and says of a name with no source that it has none.</summary>
    public bool Held { get; private set; }

    /// <summary>What to say of the name under the pointer, from what it means; null when that says nothing. Its start is where the box belongs.</summary>
    public (List<Completion> Found, int Start)? Describe(TextBuffer buffer, int line, int column) =>
        targets.At(buffer, line, column) is var (name, _) && Within(name, line, column) && targets.Describe(name) is { Count: > 0 } found ? (found, name.At.Column)
            : targets.DescribeEngine(buffer, line, column);

    /// <summary>With Ctrl held, that a name leads nowhere because it is built in; null for any other.</summary>
    public (string Text, Color Colour)? NoteAt(TextBuffer buffer, int line, int column) =>
        Held && targets.At(buffer, line, column) is var (name, places) && Within(name, line, column) && places.Count == 0
        && targets.Analysis.Words.UnknownAt(line, column) is null ? ("Built in: it has no source to go to", UiRole.TextDim) : null;

    /// <summary>Lights a name, once a jump has put it in view.</summary>
    public void Flash(TextBuffer buffer, int line, int column)
    {
        string text = buffer.Lines[line];
        int end = column;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            end++;
        (_flash, _flashed, _left) = (new TextSpan(line, column, end - column, UiCodeRole.CurrentMatch), buffer, Lit);
    }

    /// <summary>Once a frame; <paramref name="under"/> is the character under the pointer, null off the text or while a press drags.</summary>
    public void Follow(TextBuffer buffer, (int Line, int Column)? under, float delta)
    {
        Held = HostPlatform.Keyboard.IsPressed(Key.Ctrl) || HostPlatform.Keyboard.IsPressed(Key.Meta) || StartAt is not null;
        under = StartAt ?? under;
        (TextBuffer, int, int, int, int)? asked = Held && under is var (line, column) ? (buffer, buffer.Version, line, column, targets.Analysis.Landed) : null;
        if (asked != _asked)
        {
            _asked = asked;
            _link = asked is null ? null : LinkAt(buffer, under!.Value.Line, under.Value.Column);
            HostCursor.Hand(this, _link is not null);
        }

        _left -= delta;
        if (_left <= 0 || _flashed != buffer)
            _flash = null;
        // Written only when it changed: the rows shown are made again for it.
        ref TextEditor shown = ref editor.GetComponent<TextEditor>();
        var over = new TextOver(_link, _flash);
        if (shown.Over != over)
            shown.Over = over;
    }

    /// <summary>The view closes, or another text is put in it: nothing is followed any more.</summary>
    public void Forget()
    {
        (_asked, _link) = (null, null);
        HostCursor.Hand(this, false);
    }

    private TextSpan? LinkAt(TextBuffer buffer, int line, int column) =>
        targets.At(buffer, line, column) is var (name, places) && Within(name, line, column) && targets.Leads(name, places)
            ? new TextSpan(line, name.At.Column, name.Name.Length, Ink) : null;

    /// <summary>Whether a column is on the name itself: a caret just past it means it too, a pointer there doesn't.</summary>
    private static bool Within(XSlang.Definition name, int line, int column) => name.At.Line == line && column >= name.At.Column && column < name.At.Column + name.Name.Length;
}
