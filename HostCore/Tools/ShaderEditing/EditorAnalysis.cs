using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What is worked out from a whole text: the names that do nothing, the globals, loop indexes and declared colours.
/// Reading them takes several milliseconds on a long file, so it happens off the frame; until a reading lands the
/// one before it stands.
/// </summary>
internal sealed class EditorAnalysis
{
    private sealed record Reading(
        List<Faded> Faded, SlangDeclared Declared, List<LoopIndex> Loops, Dictionary<string, Vector4> Colours, WordRoles Roles);

    private Reading _reading = Nothing;

    private static Reading Nothing => new([], SlangDeclared.None, [], [], WordRoles.None);
    private Task<Reading>? _next;
    private (TextBuffer Buffer, int Version)? _asked;
    private int _landed;

    public List<Faded> Faded => _reading.Faded;

    public SlangDeclared Declared => _reading.Declared;

    public List<LoopIndex> Loops => _reading.Loops;

    public Dictionary<string, Vector4> Colours => _reading.Colours;

    /// <summary>For XSlang: what each word is, from the analysis (Docs/xslang/analysis.md).</summary>
    public WordRoles Roles => _reading.Roles;

    /// <summary>How many readings have landed: asking takes in a finished one.</summary>
    public int Landed
    {
        get
        {
            if (_next is { IsCompleted: true } done)
            {
                _reading = done.Result;
                _next = null;
                _landed++;
            }

            return _landed;
        }
    }

    /// <summary>Reads the text again if it changed. One reading runs at a time: a change meanwhile is read after it.</summary>
    public void Follow(TextBuffer buffer, Func<IEnumerable<string>>? elsewhere, bool xslang)
    {
        if (_next is not null || _asked == (buffer, buffer.Version))
            return;
        _asked = (buffer, buffer.Version);
        string[] lines = [.. buffer.Lines];
        string[] others = [.. elsewhere?.Invoke() ?? []];
        _next = Task.Run(() => new Reading(
            SlangUnused.Find(lines, others), SlangDeclared.Find(lines, others), SlangLoops.Find(lines), SlangColours.Declared(lines),
            xslang ? WordRoles.Of(lines, others) : WordRoles.None));
    }

    /// <summary>Drops what was read, after another text was put in the editor.</summary>
    public void Forget() => (_reading, _next, _asked) = (Nothing, null, null);
}
