using System.Collections.Generic;

namespace Xanadu.Ui.Editing;

/// <summary>
/// Where the code has been, for IntelliJ's Ctrl+E (recent files) and Ctrl+Shift+E (recent locations): the files
/// shown, most recent first, and the places the caret jumped away from (a file changed, or many lines at once).
/// Moving line by line never counts, so typing and arrowing down stay one place.
/// </summary>
public sealed class RecentPlaces
{
    /// <summary>A place in a stack's file (the file null for the one text of a stackless shader).</summary>
    public readonly record struct Spot(string? Stack, string File, int Line, int Column);

    private const int Most = 40, Far = 8;

    private readonly List<(string? Stack, string File)> _files = [];
    private readonly List<Spot> _spots = [];
    private Spot? _here;

    /// <summary>The files shown, most recent first, the one shown now among them.</summary>
    public IReadOnlyList<(string? Stack, string File)> Files => _files;

    /// <summary>The places left by a jump, most recent first.</summary>
    public IReadOnlyList<Spot> Spots => _spots;

    /// <summary>Each frame: where the caret is.</summary>
    public void Follow(string? stack, string file, int line, int column)
    {
        if (_files.Count == 0 || _files[0] != (stack, file))
        {
            _files.Remove((stack, file));
            _files.Insert(0, (stack, file));
            if (_files.Count > Most)
                _files.RemoveAt(_files.Count - 1);
        }

        if (_here is { } was && (was.Stack != stack || was.File != file || Math.Abs(was.Line - line) >= Far))
            Remember(was);
        _here = new Spot(stack, file, line, column);
    }

    /// <summary>A place goes first; one already listed near it goes.</summary>
    private void Remember(Spot spot)
    {
        _spots.RemoveAll(s => s.Stack == spot.Stack && s.File == spot.File && Math.Abs(s.Line - spot.Line) < Far);
        _spots.Insert(0, spot);
        if (_spots.Count > Most)
            _spots.RemoveAt(_spots.Count - 1);
    }
}
