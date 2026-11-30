using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// Where a name the code declares is used, for renaming it: every place of it
/// that means the same thing, comments and strings left out. A name declared
/// inside a function (a local or a parameter) is that function's; one declared
/// at the top (a uniform, a function, a struct) is the whole file's, except in
/// functions that declare their own. A field of the code's own struct is its
/// declaration, every <c>.field</c> and every bare use in the struct's own methods that don't declare their own. Names the code doesn't declare (the
/// library's, the host's, Slang's) can't be renamed. The same places give a
/// name's declaration, for going to it.
/// </summary>
public static class SlangRename
{
    /// <summary>
    /// Every place (line, column) of the name at a column, the one there included, or null when
    /// there is no name there or the code doesn't declare it.
    /// </summary>
    public static (string Name, List<(int Line, int Column)> Places)? Find(IReadOnlyList<string> lines, int line, int column) =>
        Find(new SlangNames(lines), line, column);

    /// <summary>The same of a text already read, for a reader asking about many of its names.</summary>
    internal static (string Name, List<(int Line, int Column)> Places)? Find(SlangNames text, int line, int column) =>
        Resolve(text, line, column) is { } found ? (found.Name, found.Places.Select(text.Place).ToList()) : null;

    /// <summary>
    /// Where the name at a column is declared (line, column of the name there), or null when
    /// there is no name there or the code doesn't declare it.
    /// </summary>
    public static (int Line, int Column)? Declaration(IReadOnlyList<string> lines, int line, int column)
    {
        var text = new SlangNames(lines);
        if (Resolve(text, line, column) is not { } found)
            return null;
        // The first of its places that declares it: a field's in its struct, a local's in its function.
        foreach (int index in found.Places)
        {
            if (found.Declarations.Contains(index))
                return text.Place(index);
        }

        return null;
    }

    /// <summary>The name at a column, its places as offsets and where it is declared.</summary>
    private static (string Name, List<int> Places, List<int> Declarations)? Resolve(SlangNames text, int line, int column)
    {
        string code = text.Code;
        int at = text.Offset(line, column);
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

        List<SlangNames.Block> blocks = text.Blocks;
        var uses = text.Uses(name).Select(index => (Index: index, Member: SlangNames.MemberAt(code, index))).ToList();
        List<int> declarations = text.Declarations(name);
        // The block each declaration belongs to: null for the top (a uniform, or a function's or struct's own name).
        SlangNames.Block? Owner(int d) => BlockOf(blocks, d) is { } b && (d > b.Open || Parens(code, b.Start, d) > 0) ? b : null;
        // A field is declared straight in a struct, outside its methods; a method's own (a parameter, a local) shadows it there.
        var fields = declarations.Where(d => Owner(d) is { Struct: true } b && Method(code, b, d) is null).ToList();
        bool Field(int u) => BlockOf(blocks, u) is { Struct: true } b && fields.Exists(d => Owner(d) == b)
                             && (Method(code, b, u) is not { } m || !declarations.Exists(d => d >= m.From && d < m.To));
        bool member = SlangNames.MemberAt(code, start) || Field(start);

        List<int> found;
        if (member)
        {
            // A field: declared in one of the code's structs, used after a dot or bare in its own methods.
            if (fields.Count == 0)
                return null;
            found = [.. uses.Where(u => u.Member || Field(u.Index)).Select(u => u.Index)];
        }
        else
        {
            var plain = uses.Where(u => !u.Member).Select(u => u.Index).ToList();
            // Declared in the function round the caret: only that function's.
            if (BlockOf(blocks, start) is { Struct: false } here && declarations.Exists(d => Owner(d) == here))
                found = [.. plain.Where(u => BlockOf(blocks, u) == here)];
            else if (declarations.Exists(d => Owner(d) is null))
            {
                // Declared at the top: everywhere but functions that declare their own, and structs with a field of that name.
                var shadowing = blocks.Where(b => declarations.Exists(d => Owner(d) == b)).ToList();
                found = [.. plain.Where(u => BlockOf(blocks, u) is not { } b || !shadowing.Contains(b))];
            }
            else
                return null;
        }

        if (!found.Contains(start))
            return null;
        return (name, found, declarations);
    }

    /// <summary>The method of a struct's block round an offset, from where its signature starts to past its body; null between them.</summary>
    private static (int From, int To)? Method(string code, SlangNames.Block block, int index)
    {
        int depth = 0, from = block.Open + 1;
        for (int i = block.Open + 1; i < block.End; i++)
        {
            char c = code[i];
            if (c == '{' && depth++ == 0 && index < from)
                return null;
            if (c == '}' && --depth == 0)
            {
                if (index >= from && index <= i)
                    return (from, i + 1);
                from = i + 1;
            }
            else if (c == ';' && depth == 0)
                from = i + 1;
        }

        return null;
    }

    /// <summary>How many round brackets are open at an offset, counting from a block's start (its parameters).</summary>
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
