using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>One occurrence of a symbol in a set of files: 0-based file index, line and column.</summary>
public readonly record struct SymbolUsage(int File, int Line, int Column, bool IsDeclaration);

/// <summary>
/// Finds every usage (and declaration) of the identifier at a caret across one or more Slang files,
/// respecting function-local scope, shadowing, struct fields and comments/strings.
/// </summary>
public static class SlangUsages
{
    /// <summary>Finds usages of the identifier at (<paramref name="line"/>, <paramref name="column"/>) in one file.</summary>
    public static (string Name, List<SymbolUsage> Places)? Find(IReadOnlyList<string> lines, int line, int column) =>
        Find([lines], 0, line, column);

    /// <summary>
    /// Finds usages of the identifier at (<paramref name="line"/>, <paramref name="column"/>) of
    /// <paramref name="files"/>[<paramref name="currentFile"/>] across all <paramref name="files"/>.
    /// Locals and parameters stay within their enclosing function; struct fields match struct declarations and
    /// <c>.field</c> accesses; top-level and library names match across all files where not shadowed.
    /// </summary>
    public static (string Name, List<SymbolUsage> Places)? Find(
        IReadOnlyList<IReadOnlyList<string>> files, int currentFile, int line, int column)
    {
        if (currentFile < 0 || currentFile >= files.Count)
            return null;

        var current = new SlangNames(files[currentFile]);
        string code = current.Code;
        int at = current.Offset(line, column);
        if (at < 0 || at > code.Length)
            return null;

        static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';
        int start = at, end = at;
        while (start > 0 && Word(code[start - 1]))
            start--;
        while (end < code.Length && Word(code[end]))
            end++;
        if (start == end || char.IsDigit(code[start]))
            return null;

        string name = code[start..end];
        if (SlangSyntax.IsKeyword(name))
            return null;

        List<SlangNames.Block> blocks = current.Blocks;
        List<int> declarations = current.Declarations(name);
        bool member = SlangNames.MemberAt(code, start)
            || declarations.Exists(d => Owner(code, blocks, d) is { Struct: true } b && b.Start <= start && start < b.End);

        var places = new List<SymbolUsage>();
        if (member)
        {
            for (int f = 0; f < files.Count; f++)
            {
                SlangNames text = f == currentFile ? current : new SlangNames(files[f]);
                List<int> decls = text.Declarations(name);
                foreach (int u in text.Uses(name))
                {
                    bool isDecl = decls.Contains(u) && Owner(text.Code, text.Blocks, u) is { Struct: true };
                    if (SlangNames.MemberAt(text.Code, u) || isDecl)
                    {
                        (int l, int c) = text.Place(u);
                        places.Add(new SymbolUsage(f, l, c, isDecl));
                    }
                }
            }
        }
        else if (BlockOf(blocks, start) is { Struct: false } here && declarations.Exists(d => Owner(code, blocks, d) == here))
        {
            foreach (int u in current.Uses(name))
            {
                if (!SlangNames.MemberAt(code, u) && BlockOf(blocks, u) == here)
                {
                    (int l, int c) = current.Place(u);
                    places.Add(new SymbolUsage(currentFile, l, c, declarations.Contains(u)));
                }
            }
        }
        else
        {
            for (int f = 0; f < files.Count; f++)
            {
                SlangNames text = f == currentFile ? current : new SlangNames(files[f]);
                List<int> decls = text.Declarations(name);
                var shadowing = text.Blocks.Where(b => decls.Exists(d => Owner(text.Code, text.Blocks, d) == b)).ToList();
                foreach (int u in text.Uses(name))
                {
                    if (SlangNames.MemberAt(text.Code, u))
                        continue;
                    if (BlockOf(text.Blocks, u) is { } b && shadowing.Contains(b))
                        continue;
                    bool isDecl = decls.Contains(u) && Owner(text.Code, text.Blocks, u) is null;
                    (int l, int c) = text.Place(u);
                    places.Add(new SymbolUsage(f, l, c, isDecl));
                }
            }
        }

        return places.Count > 0 ? (name, places) : null;
    }

    private static SlangNames.Block? Owner(string code, List<SlangNames.Block> blocks, int d) =>
        BlockOf(blocks, d) is { } b && (d > b.Open || Parens(code, b.Start, d) > 0) ? b : null;

    private static int Parens(string code, int from, int to)
    {
        int depth = 0;
        for (int i = from; i < to; i++)
            depth += code[i] == '(' ? 1 : code[i] == ')' ? -1 : 0;
        return depth;
    }

    private static SlangNames.Block? BlockOf(List<SlangNames.Block> blocks, int index)
    {
        foreach (SlangNames.Block block in blocks)
        {
            if (block.Start <= index && index < block.End)
                return block;
        }

        return null;
    }
}
