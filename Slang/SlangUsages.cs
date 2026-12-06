using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>One occurrence of a symbol in a set of files: 0-based file index, line and column.</summary>
public readonly record struct SymbolUsage(int File, int Line, int Column, bool IsDeclaration);

/// <summary>
/// Every usage (and the declaration) of the name at a caret across one or more files, from the analysis's links
/// (<see cref="Names"/>). A name none of the files declares (the library's) is every place it is named the same way.
/// </summary>
public static class SlangUsages
{
    /// <summary>Finds usages of the identifier at (<paramref name="line"/>, <paramref name="column"/>) in one file.</summary>
    public static (string Name, List<SymbolUsage> Places)? Find(IReadOnlyList<string> lines, int line, int column) =>
        Find([lines], 0, line, column);

    /// <summary>
    /// Finds usages of the identifier at (<paramref name="line"/>, <paramref name="column"/>) of
    /// <paramref name="files"/>[<paramref name="currentFile"/>] across all <paramref name="files"/>.
    /// </summary>
    public static (string Name, List<SymbolUsage> Places)? Find(IReadOnlyList<IReadOnlyList<string>> files, int currentFile, int line, int column) =>
        Find(Names.Of(files.Select(lines => string.Join('\n', lines))), currentFile, line, column);

    /// <summary>The same of texts already read.</summary>
    public static (string Name, List<SymbolUsage> Places)? Find(Names names, int currentFile, int line, int column)
    {
        if (names.NameAt(currentFile, line, column) is not { } name || SlangSyntax.IsKeyword(name))
            return null;
        List<SymbolUsage> places = names.SymbolAt(currentFile, line, column) is { } symbol
            ? [.. symbol.Uses.Select(use => new SymbolUsage(use.File, use.Line, use.Column, false))
                .Append(new SymbolUsage(symbol.Declaration.File, symbol.Declaration.Line, symbol.Declaration.Column, true))]
            : [.. names.Undeclared(currentFile, line, column).Select(use => new SymbolUsage(use.File, use.Line, use.Column, false))];
        return places.Count > 0 ? (name, [.. places.OrderBy(place => (place.File, place.Line, place.Column))]) : null;
    }
}
