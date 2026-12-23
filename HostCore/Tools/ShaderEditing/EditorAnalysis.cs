using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Core;
using System.Numerics;
using System.Threading.Tasks;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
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
        List<Faded> Faded, SlangDeclared Declared, List<LoopIndex> Loops, Dictionary<string, Vector4> Colours, SlangWords Words,
        List<TextBand> Bands, global::XSlang.Names? Names = null, (TextBuffer Buffer, int Version)? Of = null)
    {
        public IReadOnlyList<Entity> Others { get; init; } = [];
        public IReadOnlyList<ModuleText> Modules { get; init; } = [];
        public IReadOnlySet<string> NamedElsewhere { get; init; } = new HashSet<string>();
        public bool XSlang { get; init; }
    }

    /// <summary>The folder frame lists' modules are named from.</summary>
    public static readonly string Root = GamePaths.Full("Assets/Shaders/Spine");

    private Reading _reading = Nothing;

    private static Reading Nothing => new([], SlangDeclared.None, [], [], SlangWords.None, []);
    private Task<Reading>? _next;
    private (TextBuffer Buffer, int Version)? _requested;
    private int _landed;

    public List<Faded> Faded => _reading.Faded;

    public SlangDeclared Declared => _reading.Declared;

    public List<LoopIndex> Loops => _reading.Loops;

    public Dictionary<string, Vector4> Colours => _reading.Colours;

    /// <summary>What each word is, from the analysis (Docs/xslang/analysis.md), the library and Slang.</summary>
    public SlangWords Words => _reading.Words;

    /// <summary>Why the name at a place is faded, or that nothing declares it; null for a name that is neither.</summary>
    public (string Text, Color Colour)? NoteAt(int line, int column)
    {
        foreach (Faded faded in Faded)
        {
            if (faded.Line == line && faded.Column <= column && column < faded.Column + faded.Length)
                return (faded.Reason, UiRole.Warn);
        }

        return Words.UnknownAt(line, column) is { } unknown
            ? ($"Nothing here, in the modules this file uses or in the library is called {unknown}", UiRole.Bad) : null;
    }

    /// <summary>Faint boxes behind systems, fragment functions and <c>each fragment</c> blocks.</summary>
    public List<TextBand> Bands => _reading.Bands;

    /// <summary>The analysis of the text as it is now (the shown text first, then the stack's others); null while a newer reading is due.</summary>
    public global::XSlang.Names? NamesFor(TextBuffer buffer) => Landed >= 0 && _reading.Of == (buffer, buffer.Version) ? _reading.Names : null;

    /// <summary>The last reading's analysis, whatever has been typed since.</summary>
    public global::XSlang.Names? Names => _reading.Names;

    /// <summary>The stack's other texts read with the shown one: the analysis's files after its first, in order; then come <see cref="Modules"/>.</summary>
    public IReadOnlyList<Entity> Others => _reading.Others;

    /// <summary>The modules read as outlines, in order.</summary>
    public IReadOnlyList<ModuleText> Modules => _reading.Modules;

    /// <summary>Every word of the files that use the shown module.</summary>
    public IReadOnlySet<string> NamedElsewhere => _reading.NamedElsewhere;

    /// <summary>Whether the text read was XSlang, which shares its names with the stack's others.</summary>
    public bool XSlang => _reading.XSlang;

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
    public void Follow(TextBuffer buffer, Func<IReadOnlyList<Entity>>? elsewhere, SlangHints hints, bool xslang)
    {
        if (_next is not null || _requested == (buffer, buffer.Version))
            return;
        _requested = (buffer, buffer.Version);
        var of = _requested;
        string[] lines = [.. buffer.Lines];
        IReadOnlyList<Entity> files = elsewhere?.Invoke() ?? [];
        string[] others = [.. files.Select(file => Texts.Buffer(file).Text)];
        Dictionary<string, string>? edited = files.Count > 0 ? Texts.Edited(files[0].GetComponent<Owner>().Target) : null;
        _next = Task.Run(() =>
        {
            // One analysis of the text with the stack's others answers the fading, the globals and the roles.
            string joined = string.Join('\n', lines);
            string[] texts = [joined, .. others];
            List<ModuleText> modules = xslang ? SpineOutlines.For(texts, Root, edited) : [];
            var names = global::XSlang.Names.Of(texts, modules.Select(module => module.Text));
            HashSet<string> named = modules.Count > 0 ? SpineOutlines.NamedByOpeners(joined, Root) : [];
            return new Reading(SlangUnused.Find(names, joined, named), SlangDeclared.Find(names), SlangLoops.Find(lines), SlangColours.Declared(lines),
                SlangWords.Of(names, lines, hints, xslang, modules.Count > 0), xslang ? EditorBands.Find(joined, others) : [], names, of)
                { Others = files, Modules = modules, NamedElsewhere = named, XSlang = xslang };
        });
    }

    /// <summary>Drops what was read, after another text was put in the editor.</summary>
    public void Forget() => (_reading, _next, _requested) = (Nothing, null, null);
}
