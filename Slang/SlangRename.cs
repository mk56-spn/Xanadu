using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// Where a name the code declares is used, for renaming it: its declaration and every use that means it, read from the
/// analysis's links (<see cref="Names"/>: a use's <c>Means</c>, a declaration's <c>Declares</c>). Scopes are the
/// analysis's: a local is its block's from where it is declared, a field is its struct's (bare in the struct's methods,
/// after a dot elsewhere). Names the code doesn't declare (the library's, the host's, Slang's) can't be renamed. The same
/// links give a name's declaration, for going to it.
/// </summary>
public static class SlangRename
{
    /// <summary>
    /// Every place (line, column) of the name at a column, the one there included, or null when there is no name there or
    /// the code doesn't declare it.
    /// </summary>
    public static (string Name, List<(int Line, int Column)> Places)? Find(IReadOnlyList<string> lines, int line, int column) =>
        Find(Names.Of([string.Join('\n', lines)]), line, column);

    /// <summary>The same of a text already read, for a reader asking about many of its names.</summary>
    public static (string Name, List<(int Line, int Column)> Places)? Find(Names names, int line, int column) =>
        names.SymbolAt(0, line, column) is { Declaration.File: 0 } symbol
            ? (symbol.Name, [.. symbol.Places.Where(place => place.File == 0).Select(place => (place.Line, place.Column)).Order()])
            : null;

    /// <summary>Where the name at a column is declared (line, column of the name there), or null when there is no name there or the code doesn't declare it.</summary>
    public static (int Line, int Column)? Declaration(IReadOnlyList<string> lines, int line, int column) =>
        Names.Of([string.Join('\n', lines)]).SymbolAt(0, line, column) is { } symbol ? (symbol.Declaration.Line, symbol.Declaration.Column) : null;
}
