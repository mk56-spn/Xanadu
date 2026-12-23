using System.Collections.Generic;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the completion list offers in a frame list. A text typed into takes a few frames to read again
/// (<see cref="CaretNames"/>): while the caret stays in a word, what was read for its place is narrowed by its letters at
/// once; at a new place the list waits for the reading.
/// </summary>
internal sealed class FrameProposals(CaretNames names)
{
    private FrameCompletions? _place;

    /// <summary>Whether everything that fits is listed: the list was asked for by its key, at this place.</summary>
    private bool _all;

    /// <summary>Where a list was asked for, by typing or by the key, that no reading has answered yet.</summary>
    private (TextBuffer Buffer, int Version, int Line, int Column)? _due;

    /// <summary>What to offer at the caret and the column it replaces from; null when there is nothing, or nothing yet.</summary>
    /// <param name="ask">Whether the list may open: an edit or the key asked for it, now or when the reading that answers was due.</param>
    /// <param name="all">Whether the key asked: then everything that can stand there is offered.</param>
    public List<Completion>? At(TextBuffer buffer, ref bool ask, bool all, out int start)
    {
        var here = (buffer, buffer.Version, buffer.Line, buffer.Column);
        if (ask)
            _due = here;
        bool due = _due == here;
        string line = buffer.Lines[buffer.Line];
        FrameCompletions? place = names.At(buffer, due);
        if (place is not null)
            _due = null;
        else if (_place?.Holds(line, buffer.Line, buffer.Column) == true)
            place = _place;
        // A key pressed twice, or letters typed after it, still ask for all of the same place.
        _all = all || (_all && place is not null && _place?.Holds(line, buffer.Line, buffer.Column) == true);
        _place = place ?? (due ? _place : null);
        ask |= due;
        start = place?.Start ?? buffer.Column;
        return place?.At(line[start..buffer.Column], _all);
    }

    /// <summary>The live template named by the word before the caret, when a statement can start there.</summary>
    public Completion? TemplateAt(TextBuffer buffer, out int start)
    {
        start = 0;
        string line = buffer.Lines[buffer.Line];
        if ((names.At(buffer, true) ?? _place) is not { } place || !place.Holds(line, buffer.Line, buffer.Column))
            return null;
        start = place.Start;
        string typed = line[start..buffer.Column];
        return place.At(typed, false)?.Find(found => found.Kind == CompletionKind.Snippet && found.Name == typed) is { Text: not null } template ? template : null;
    }
}
