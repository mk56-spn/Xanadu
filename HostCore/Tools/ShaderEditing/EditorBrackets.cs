using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>The editor's brackets: each in its owner's colour, the pair at the caret lit and boxed.</summary>
internal sealed class EditorBrackets
{
    /// <summary>How much of its owner's colour a bracket takes, the rest being the background: dimmer than the name, so the name leads.</summary>
    private const float Strength = 0.7f;

    private readonly Dictionary<(int Line, int Column), Color> _colours = [];

    /// <summary>The matched brackets and what they were matched from: matching reads every line, so not on every redraw.</summary>
    private List<Bracket> _matched = [];
    private (TextBuffer Buffer, int Text, int Tokens)? _from;

    /// <param name="tokens">What else the tokens depend on, besides the text.</param>
    /// <param name="line">A line's tokens.</param>
    public void Prepare(TextBuffer buffer, int tokens, Func<int, List<Token>> line, List<TextCell> boxed)
    {
        if (_from != (buffer, buffer.Version, tokens))
        {
            _from = (buffer, buffer.Version, tokens);
            _matched = SlangBrackets.Find(buffer.Lines, line);
        }

        // The bracket just after the caret, else the one just before it.
        int active = _matched.FindIndex(b => b.Line == buffer.Line && b.Column == buffer.Column);
        if (active < 0)
            active = _matched.FindIndex(b => b.Line == buffer.Line && b.Column == buffer.Column - 1);
        int partner = active >= 0 ? _matched[active].Partner : -1;

        _colours.Clear();
        for (int i = 0; i < _matched.Count; i++)
        {
            Bracket bracket = _matched[i];
            Color full = !bracket.Matched ? UiRole.Bad : bracket.Owner is { } owner ? SlangTokenColours.Of(owner) : UiCodeRole.Plain;
            bool lit = bracket.Matched && (i == active || i == partner);
            _colours[(bracket.Line, bracket.Column)] = lit || !bracket.Matched ? full : UiPaint.Faded(full, Strength);
        }

        if (partner >= 0)
        {
            boxed.Add(new TextCell(_matched[active].Line, _matched[active].Column));
            boxed.Add(new TextCell(_matched[partner].Line, _matched[partner].Column));
        }
    }

    /// <summary>Draws a line's brackets over the colours its columns have.</summary>
    public void Colour(int line, Color?[] colours)
    {
        for (int c = 0; c < colours.Length; c++)
        {
            if (_colours.TryGetValue((line, c), out Color bracket))
                colours[c] = bracket;
        }
    }

    /// <summary>Ctrl+Shift+M: the partner of the bracket at (or just before) the caret, or null when not on one.</summary>
    public (int Line, int Column)? PartnerAt(TextBuffer buffer)
    {
        int active = _matched.FindIndex(b => b.Line == buffer.Line && b.Column == buffer.Column);
        if (active < 0)
            active = _matched.FindIndex(b => b.Line == buffer.Line && b.Column == buffer.Column - 1);
        if (active < 0 || _matched[active].Partner is not (>= 0 and int partner))
            return null;
        return (_matched[partner].Line, _matched[partner].Column);
    }

    public void Forget() => _from = null;
}
