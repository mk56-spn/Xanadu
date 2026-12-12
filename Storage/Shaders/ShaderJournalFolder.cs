using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.Slang;

namespace Xanadu.Storage.Shaders;

/// <summary>
/// The shader IDE's journal: every stack's unsaved edits, so a crash loses at most the last few seconds. Under
/// <paramref name="root"/> (the player's <c>user://shader-journal</c>, never the repo) a folder a stack, its path with
/// <c>/</c> as <c>~</c>, holding each of its files the same way (<c>game~swarm~ship.xs</c>). Each write replaces the
/// whole journal: a stack saved or reverted since leaves it.
/// </summary>
public sealed class ShaderJournalFolder(string root)
{
    private const char Slash = '~';
    private const string Writing = ".writing";

    /// <summary>Makes the journal hold <paramref name="stacks"/> and nothing else.</summary>
    public void Write(IReadOnlyList<JournalledStack> stacks)
    {
        Directory.CreateDirectory(root);
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (JournalledStack stack in stacks)
        {
            string folder = Path.Combine(root, Flat(stack.Stack));
            kept.Add(Path.GetFullPath(folder));
            Directory.CreateDirectory(folder);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (StackFile file in stack.Files)
            {
                string name = Flat(file.Name);
                names.Add(name);
                string path = Path.Combine(folder, name);
                if (File.Exists(path) && File.ReadAllText(path) == file.Text)
                    continue;
                // Written aside and moved in, so a crash mid-write leaves the last whole copy.
                File.WriteAllText(path + Writing, file.Text);
                File.Move(path + Writing, path, overwrite: true);
            }
            foreach (string old in Directory.EnumerateFiles(folder))
            {
                if (!names.Contains(Path.GetFileName(old)))
                    File.Delete(old);
            }
        }
        foreach (string folder in Directory.EnumerateDirectories(root))
        {
            if (!kept.Contains(Path.GetFullPath(folder)))
                Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Every stack the journal holds, with its files; none when there is no journal.</summary>
    public IReadOnlyList<JournalledStack> Read()
    {
        if (!Directory.Exists(root))
            return [];
        return
        [
            .. Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal).Select(folder => new JournalledStack(
                Unflat(Path.GetFileName(folder)),
                [
                    .. Directory.EnumerateFiles(folder).Where(path => !path.EndsWith(Writing, StringComparison.Ordinal))
                        .Order(StringComparer.Ordinal).Select(path => new StackFile(Unflat(Path.GetFileName(path)), File.ReadAllText(path))),
                ])),
        ];
    }

    private static string Flat(string path) => path.Replace('/', Slash);

    private static string Unflat(string name) => name.Replace(Slash, '/');
}
