using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.Slang;

namespace Xanadu.Storage.Shaders;

/// <summary>
/// The shader IDE's journal: every stack's unsaved edits, so a crash loses at most the last few seconds. Under
/// <paramref name="root"/> (in the player's folder, never the repo) a folder a running IDE, which it alone writes and
/// holds a lock in, so two open at once keep their own; in it a folder a stack, its path with <c>/</c> as <c>~</c>,
/// holding each of its files the same way (<c>game~swarm~ship.xs</c>). Each write replaces the IDE's whole journal: a
/// stack saved or reverted since leaves it. A folder nobody holds is an IDE that ended: the next one to read takes it over.
/// </summary>
public sealed class ShaderJournalFolder(string root) : IDisposable
{
    private const char Slash = '~';
    private const string Lock = ".lock";

    private readonly string _own = Path.Combine(root, Guid.NewGuid().ToString("N"));
    private FileStream? _held;

    /// <summary>The ended IDEs' folders read, with their locks: gone once their edits are in this one's journal.</summary>
    private readonly List<(string Folder, FileStream Held)> _taken = [];

    /// <summary>Makes this IDE's journal hold <paramref name="stacks"/> and nothing else.</summary>
    public void Write(IReadOnlyList<JournalledStack> stacks)
    {
        Directory.CreateDirectory(_own);
        _held ??= Hold(_own) ?? throw new IOException($"{_own} is another IDE's journal");
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (JournalledStack stack in stacks)
        {
            string folder = Path.Combine(_own, Flat(stack.Stack));
            kept.Add(folder);
            Directory.CreateDirectory(folder);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (StackFile file in stack.Files)
            {
                string name = Flat(file.Name);
                names.Add(name);
                ShaderStack.WriteFile(Path.Combine(folder, name), file.Text);
            }
            foreach (string old in Directory.EnumerateFiles(folder))
            {
                if (!names.Contains(Path.GetFileName(old)))
                    File.Delete(old);
            }
        }
        foreach (string folder in Directory.EnumerateDirectories(_own))
        {
            if (!kept.Contains(folder))
                Directory.Delete(folder, recursive: true);
        }
        foreach ((string folder, FileStream held) in _taken)
        {
            held.Dispose();
            Directory.Delete(folder, recursive: true);
        }
        _taken.Clear();
    }

    /// <summary>Every stack in this IDE's journal and in those of IDEs that ended, the newest first; a stack can be in more than one.</summary>
    public IReadOnlyList<JournalledStack> Read()
    {
        if (!Directory.Exists(root))
            return [];
        foreach (string folder in Directory.EnumerateDirectories(root))
            if (folder != _own && !_taken.Exists(t => t.Folder == folder) && Hold(folder) is { } held)
                _taken.Add((folder, held));
        return
        [
            .. _taken.Select(t => t.Folder).Append(_own).Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories)
                .Select(folder => (Folder: folder, Files: Files(folder)))
                .Where(stack => stack.Files.Count > 0)
                .OrderByDescending(stack => stack.Files.Max(File.GetLastWriteTimeUtc))
                .Select(stack => new JournalledStack(Unflat(Path.GetFileName(stack.Folder)),
                    [.. stack.Files.Select(path => new StackFile(Unflat(Path.GetFileName(path)), File.ReadAllText(path)))])),
        ];
    }

    private static List<string> Files(string folder) =>
        [.. Directory.EnumerateFiles(folder).Where(path => !path.EndsWith(ShaderStack.Writing, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    /// <summary>Takes <paramref name="folder"/>'s lock, which ends with the process that has it; null while another does.</summary>
    private static FileStream? Hold(string folder)
    {
        try
        {
            return new FileStream(Path.Combine(folder, Lock), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string Flat(string path) => path.Replace('/', Slash);

    private static string Unflat(string name) => name.Replace(Slash, '/');

    public void Dispose()
    {
        _held?.Dispose();
        _held = null;
        foreach ((_, FileStream held) in _taken)
            held.Dispose();
        _taken.Clear();
    }
}
