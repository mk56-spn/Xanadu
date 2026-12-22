using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>A use of a name in a file of the project: its place (from 0), its line's text, and whether it is certain (<see cref="Use"/>).</summary>
public readonly record struct ProjectUse(string Path, int Line, int Column, string Preview, bool Sure);

/// <summary>
/// Where the project uses what a module declares, open or not: each file that has the word and can reach the module, analysed
/// with the modules it uses and asked what names that declaration. It reads many files, so it is for off the frame.
/// </summary>
public static class SpineUsages
{
    /// <param name="path">The module's file.</param>
    /// <param name="line">Where the name is declared in it (its own <c>module a.b;</c> name for the uses of the module), from 0.</param>
    /// <param name="open">The texts being edited by their path, read in place of their files.</param>
    /// <param name="skip">The files already looked through (the stack's own).</param>
    public static List<ProjectUse> Find(string path, int line, int column, string name, string root, IReadOnlyDictionary<string, string> open, IReadOnlySet<string> skip)
    {
        string module = Path.ChangeExtension(Path.GetRelativePath(root, path), null).Replace(Path.DirectorySeparatorChar, '.');
        string[] outline = ModuleOutline.Of(SpineOutlines.TextOf(path, open)).Split('\n');
        // A name inside a function isn't in the module's outline: no other file can mean it.
        if (line >= outline.Length || column > outline[line].Length || !outline[line].AsSpan(column).StartsWith(name))
            return [];
        bool itself = outline[line].AsSpan().TrimStart().StartsWith("module ");
        List<string> files = itself ? SpineOutlines.Opening(module, root, open) : SpineOutlines.Naming(name, module, root, open);
        return [.. files.Where(file => !skip.Contains(file)).AsParallel().AsOrdered().SelectMany(file => In(file, path, line, column, root, open))];
    }

    private static List<ProjectUse> In(string file, string path, int line, int column, string root, IReadOnlyDictionary<string, string> open)
    {
        string text = SpineOutlines.TextOf(file, open);
        List<ModuleText> modules = SpineOutlines.For([text], root, open);
        int at = modules.FindIndex(module => module.Path == path);
        if (at < 0)
            return [];
        string[] lines = text.Split('\n');
        return [.. Names.Of([text], modules.Select(module => module.Text)).UsesOf(new Place(at + 1, line, column))
            .Where(use => use.At.File == 0).Select(use => new ProjectUse(file, use.At.Line, use.At.Column, lines[use.At.Line].Trim(), use.Sure))];
    }
}
