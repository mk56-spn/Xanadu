using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The engine's names and the place each keeps in every world (Docs/xslang/spine.md §9.6): a buffer's slot in the
/// addresses' block, a number's word in the numbers' block. The first world to use a name gives it the next place, and it
/// is written down beside the caches, after the ones the engine's build gave out (<see cref="FileName"/>), so an engine program is the same to the driver whatever
/// game runs it. Nothing hangs on two machines agreeing: a plan keeps the places it was made with.
/// </summary>
public sealed class SpinePlaces
{
    public const string FileName = "spine_places.txt";

    /// <summary>The words of the numbers' block and the slots of the addresses': 4 KB each, the most a uniform block of SDL_GPU's holds.</summary>
    public const int Words = 1024, Slots = 512;

    /// <summary>The words of the table of watched sites (<see cref="SpineSites"/>), one a declaration that has any.</summary>
    public const int Sites = 4096;

    /// <summary>The first word of the block is no name's: a program reads the numbers' block whether or not its plan has any.</summary>
    private const int FirstWord = 2;

    private static readonly Dictionary<string, SpinePlaces> Open = [];
    private static readonly SpinePlaces Unwritten = new(null);

    private readonly string? _file;
    private readonly Dictionary<string, int> _slots = [], _words = [], _sites = [];
    private readonly List<string> _new = [];
    private int _read, _slot = SpinePlan.FirstUserSlot, _word = FirstWord, _site;

    private SpinePlaces(string? file) => _file = file;

    /// <summary>The places kept with the caches this compile uses.</summary>
    internal static SpinePlaces Here
    {
        get
        {
            if (SlangShaders.CacheFolder is not { } folder)
                return Unwritten;
            lock (Open)
                return Open.TryGetValue(folder, out SpinePlaces? open) ? open : Open[folder] = new SpinePlaces(Started(folder));
        }
    }

    /// <summary>This engine build's list in <paramref name="folder"/>, begun with the build's own; the lists of builds long gone are deleted.</summary>
    private static string Started(string folder)
    {
        string? built = BakedFiles.Folder is { } baked && Path.Combine(baked, FileName) is var made && File.Exists(made) ? made : null;
        if (built is null)
            return Path.Combine(folder, FileName);
        // One full of names from edits to the engine begins again: what has no place in the block is written into the programs, each game's its own.
        byte[] names = File.ReadAllBytes(built);
        string list = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(FileName)}_{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(names))[..12]}.txt");
        if (!File.Exists(list) || Taken(list) > Words * 15 / 16)
        {
            BakedFiles.Keep(list, names);
            foreach (FileInfo old in new DirectoryInfo(folder).EnumerateFiles($"{Path.GetFileNameWithoutExtension(FileName)}_*.txt").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-14)))
                old.Delete();
        }

        return list;
    }

    /// <summary>The words of the numbers' block the names in <paramref name="list"/> take.</summary>
    private static int Taken(string list) => File.ReadLines(list).Sum(line => line is ['1' or '2', ..] ? line[0] - '0' : 0);

    /// <summary>
    /// Begins a build's list, in the caches it compiles into, with the one the build before kept in <paramref name="last"/>:
    /// a program neither changed is then the same file. Not one with little room left; names long gone take some of it.
    /// </summary>
    public static void Begin(string last)
    {
        string kept = Path.Combine(last, FileName);
        if (Here._file is { } file && File.Exists(kept) && Taken(kept) < Words * 7 / 8)
            BakedFiles.Keep(file, File.ReadAllBytes(kept));
    }

    /// <summary>
    /// The engine's build keeps the places it gave out in <paramref name="folder"/>, for launches and the next build
    /// (<see cref="Begin"/>) to begin with.
    /// </summary>
    public static void Keep(string folder)
    {
        SpinePlaces here = Here;
        if (here._file is not { } file || !File.Exists(file))
            return;
        if (here._word > Words)
            throw new InvalidOperationException($"Spine: the engine's own numbers take over {Words} words");
        File.Copy(file, Path.Combine(folder, FileName), overwrite: true);
    }

    /// <summary>
    /// The places of <paramref name="slots"/> and <paramref name="numbers"/> (a name, and whether it takes two words), in the
    /// order given when they are new. A number there is no room for is left out: its value is written into the programs.
    /// </summary>
    internal (Dictionary<string, int> Slots, Dictionary<string, int> Words) Of(IReadOnlyList<string> slots, IReadOnlyList<(string Name, bool Wide)> numbers)
    {
        lock (_slots)
        {
            if (slots.Any(n => !_slots.ContainsKey(n)) || numbers.Any(n => !_words.ContainsKey(n.Name)))
                Add([.. slots.Select(n => (_slots, "s " + n)), .. numbers.Select(n => (_words, (n.Wide ? "2 " : "1 ") + n.Name))]);
            return (slots.ToDictionary(n => n, n => _slots[n]),
                numbers.Where(n => _words.GetValueOrDefault(n.Name, -1) >= 0).ToDictionary(n => n.Name, n => _words[n.Name]));
        }
    }

    /// <summary>
    /// The slots <paramref name="count"/> of a game's buffers take: from the back, past each the engine's have in the same
    /// world (<paramref name="engine"/>), whose list also holds names this world doesn't use.
    /// </summary>
    internal static int[] Left(IReadOnlySet<int> engine, int count)
    {
        int[] left = [.. Enumerable.Range(SpinePlan.FirstUserSlot, Slots - SpinePlan.FirstUserSlot).Reverse().Where(at => !engine.Contains(at)).Take(count)];
        if (left.Length < count || engine.Any(at => at >= Slots))
            throw new XSlang.XsError("spine", 0, $"a program reaches at most {Slots} buffers, lists and streams");
        return left;
    }

    /// <summary>The place of a declaration's watched sites, in the table a hit finds their numbers in.</summary>
    internal int Site(string name)
    {
        lock (_slots)
        {
            if (!_sites.ContainsKey(name))
                Add([(_sites, "h " + name)]);
            return _sites[name] < Sites ? _sites[name] : throw new InvalidOperationException($"Spine: over {Sites} declarations have loops, bounds or asserts to watch");
        }
    }

    /// <summary>Another process may be adding too: its names are read first, and the file is held until ours are in it.</summary>
    private void Add(IReadOnlyList<(Dictionary<string, int> Placed, string Line)> names)
    {
        using FileStream? file = Held();
        if (file is not null)
        {
            using var reader = new StreamReader(file, leaveOpen: true);
            foreach (string line in reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(_read))
                Place(line);
        }
        _new.Clear();
        foreach ((Dictionary<string, int> placed, string line) in names)
            New(placed, line);
        if (file is null)
            return;
        file.Seek(0, SeekOrigin.End);
        using var writer = new StreamWriter(file, leaveOpen: true);
        foreach (string line in _new)
            writer.Write(line + "\n");
    }

    private void New(Dictionary<string, int> placed, string line)
    {
        if (placed.ContainsKey(line[2..]))
            return;
        Place(line);
        _new.Add(line);
    }

    private void Place(string line)
    {
        _read++;
        string name = line[2..];
        if (line[0] == 's')
            _slots.TryAdd(name, _slot++);
        else if (line[0] == 'h')
            _sites.TryAdd(name, _site++);
        else
        {
            int size = line[0] - '0', at = size == 2 ? (_word + 1) & ~1 : _word;
            bool fits = at + size <= Words;
            _words.TryAdd(name, fits ? at : -1);
            _word = fits ? at + size : _word;
        }
    }

    private FileStream? Held()
    {
        if (_file is null)
            return null;
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        for (int tries = 0; ; tries++)
        {
            try
            {
                return new FileStream(_file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (tries < 200)
            {
                System.Threading.Thread.Sleep(5);
            }
        }
    }
}
