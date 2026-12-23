using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Xanadu.Core;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The names a frame list sees, read for what follows the typing: the completion list and signature help. It reads the shown
/// text and only the outlines of the modules it uses, off the frame, so it lands several times sooner than
/// <see cref="EditorAnalysis"/>, which reads every file of the stack.
/// </summary>
internal sealed class CaretNames
{
    /// <summary>One reading; no names for a text that is no frame list.</summary>
    private sealed record Reading(TextBuffer Buffer, int Version, global::XSlang.Names? Names, FrameCompletions? AtCaret);

    private Reading? _reading;
    private Task<Reading>? _next;
    private (TextBuffer Buffer, int Version)? _requested;
    private int _landed;

    /// <summary>How many readings have landed: asking takes in a finished one.</summary>
    public int Landed
    {
        get
        {
            if (_next is { IsCompleted: true } done)
            {
                (_reading, _next) = (done.Result, null);
                _landed++;
            }

            return _landed;
        }
    }

    /// <summary>Whether a text was a frame list when last read (Docs/xslang/frame-lists.md).</summary>
    public bool Frames(TextBuffer buffer) => Landed > 0 && _reading!.Buffer == buffer && _reading.Names is not null;

    /// <summary>The names of a text as it is now; null while a newer reading is due.</summary>
    public global::XSlang.Names? For(TextBuffer buffer) => Frames(buffer) && _reading!.Version == buffer.Version ? _reading.Names : null;

    /// <summary>
    /// What can be written at the caret, from the text as it is now; null while a newer reading is due. What the caret's place
    /// takes is read with the text; for another place, reached since, only when <paramref name="anywhere"/> is given.
    /// </summary>
    public FrameCompletions? At(TextBuffer buffer, bool anywhere)
    {
        if (For(buffer) is not { } names)
            return null;
        string line = buffer.Lines[buffer.Line];
        return _reading!.AtCaret is { } read && read.Holds(line, buffer.Line, buffer.Column) ? read
            : anywhere ? FrameCompletions.Read(names, line, buffer.Line, buffer.Column, EditorAnalysis.Root) : null;
    }

    /// <summary>Reads the text again if it changed. One reading runs at a time: a change meanwhile is read after it.</summary>
    public void Follow(TextBuffer buffer, Func<IReadOnlyList<Entity>>? elsewhere, bool xslang)
    {
        if (Landed >= 0 && _next is not null || !xslang || _requested == (buffer, buffer.Version))
            return;
        _requested = (buffer, buffer.Version);
        (int version, int line, int column) = (buffer.Version, buffer.Line, buffer.Column);
        (string text, string caretLine) = (buffer.Text, buffer.Lines[line]);
        Dictionary<string, string>? edited = elsewhere?.Invoke() is [var file, ..] ? Texts.Edited(file.GetComponent<Owner>().Target) : null;
        _next = Task.Run(() =>
        {
            List<ModuleText> modules = SpineOutlines.For([text], EditorAnalysis.Root, edited);
            if (modules.Count == 0)
                return new Reading(buffer, version, null, null);
            var names = global::XSlang.Names.Of([text], modules.Select(module => module.Text));
            return new Reading(buffer, version, names, FrameCompletions.Read(names, caretLine, line, column, EditorAnalysis.Root));
        });
    }
}
