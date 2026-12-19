using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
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
        List<Faded> Faded, SlangDeclared Declared, List<LoopIndex> Loops, Dictionary<string, Vector4> Colours, WordRoles Roles,
        List<TextBand> Bands, XSlang.Names? Names = null, (TextBuffer Buffer, int Version)? Of = null);

    private Reading _reading = Nothing;

    private static Reading Nothing => new([], SlangDeclared.None, [], [], WordRoles.None, []);
    private Task<Reading>? _next;
    private (TextBuffer Buffer, int Version)? _requested;
    private int _landed;

    public List<Faded> Faded => _reading.Faded;

    public SlangDeclared Declared => _reading.Declared;

    public List<LoopIndex> Loops => _reading.Loops;

    public Dictionary<string, Vector4> Colours => _reading.Colours;

    /// <summary>For XSlang: what each word is, from the analysis (Docs/xslang/analysis.md).</summary>
    public WordRoles Roles => _reading.Roles;

    /// <summary>Faint boxes behind systems, fragment functions and <c>each fragment</c> blocks.</summary>
    public List<TextBand> Bands => _reading.Bands;

    /// <summary>The analysis of the text as it is now (the shown text first, then the stack's others); null while a newer reading is due.</summary>
    public XSlang.Names? NamesFor(TextBuffer buffer) => Landed >= 0 && _reading.Of == (buffer, buffer.Version) ? _reading.Names : null;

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
        if (_next is not null || _requested == (buffer, buffer.Version))
            return;
        _requested = (buffer, buffer.Version);
        var of = _requested;
        string[] lines = [.. buffer.Lines];
        string[] others = [.. elsewhere?.Invoke() ?? []];
        _next = Task.Run(() =>
        {
            // One analysis of the text with the stack's others answers the fading, the globals and the roles.
            string joined = string.Join('\n', lines);
            var names = XSlang.Names.Of([joined, .. others]);
            return new Reading(SlangUnused.Find(names), SlangDeclared.Find(names), SlangLoops.Find(lines), SlangColours.Declared(lines),
                xslang ? WordRoles.Of(names) : WordRoles.None, xslang ? EditorBands.Find(joined, others) : [], names, of);
        });
    }

    /// <summary>Drops what was read, after another text was put in the editor.</summary>
    public void Forget() => (_reading, _next, _requested) = (Nothing, null, null);
}
