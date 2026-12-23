using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Osu;

namespace Xanadu.Storage.Osu;

/// <summary>
/// The osu! maps folder, <c>user://beatmaps</c>: <c>.osz</c> files as osu! shares them, put there as they are and never written. A key is
/// <c>file.osz/difficulty.osu</c>. The song and samples of a map that is opened are unpacked beside them, as sounds are played from files.
/// The skin is <paramref name="skin"/>'s sound files.
/// </summary>
public sealed class OsuMapStore(string root = "user://beatmaps", string skin = "user://ar_infinity/hitsounds") : IOsuMaps
{
    private const string Unpacked = ".unpacked";
    private static readonly string[] SoundTypes = [".wav", ".ogg", ".mp3"];

    private readonly string _root = Path.GetFullPath(GamePaths.Full(root)), _skin = Path.GetFullPath(GamePaths.Full(skin));

    public (IReadOnlyList<OsuListed> Maps, IReadOnlyList<string> Problems) List()
    {
        Directory.CreateDirectory(_root);
        var read = new DirectoryInfo(_root).GetFiles("*.osz")
            .OrderByDescending(file => file.LastWriteTimeUtc).ThenBy(file => file.Name, StringComparer.Ordinal)
            .AsParallel().AsOrdered()
            .Select(Listed)
            .ToArray();
        return ([.. read.SelectMany(one => one.Maps)], [.. read.SelectMany(one => one.Problems)]);
    }

    public OsuPlay? Open(string key)
    {
        int slash = key.IndexOf('/');
        if (slash <= 0 || Path.GetFileName(key[..slash]) != key[..slash])
            throw new ArgumentException($"'{key}' names no map in {root}");
        string path = Path.Combine(_root, key[..slash]);
        if (!File.Exists(path))
            return null;
        using ZipArchive zip = ZipFile.OpenRead(path);
        if (zip.GetEntry(key[(slash + 1)..]) is not { } entry)
            return null;

        Dictionary<string, ZipArchiveEntry> own = new(StringComparer.Ordinal);
        foreach (ZipArchiveEntry sound in zip.Entries.Where(sound => sound.FullName == sound.Name && IsSound(sound.Name)))
            own.TryAdd(OsuFile.SoundName(sound.Name), sound);
        Dictionary<string, string> usual = Directory.Exists(_skin)
            ? Directory.GetFiles(_skin).Where(IsSound).Order(StringComparer.Ordinal).DistinctBy(file => OsuFile.SoundName(Path.GetFileName(file)))
                .ToDictionary(file => OsuFile.SoundName(Path.GetFileName(file)))
            : [];

        OsuMap map = OsuMapReader.Read(OsuFile.Read(Bytes(entry)), own.Keys.ToHashSet(), usual.Keys.ToHashSet());
        ZipArchiveEntry song = zip.Entries.FirstOrDefault(file => file.FullName.Replace('\\', '/').Equals(map.Audio.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"the song {map.Audio} isn't in it");
        string into = Path.Combine(_root, Unpacked, key[..slash]);
        DateTime made = File.GetLastWriteTimeUtc(path);
        return new OsuPlay(map, Unpack(song, into, made),
            [.. map.Sounds.Select(sound => sound.Own ? Unpack(own[sound.Name], into, made) : usual.GetValueOrDefault(sound.Name, ""))]);
    }

    /// <summary>A file's maps. A zip can hold two entries of one name: the first is the one <see cref="Open"/> finds, so only it is listed.</summary>
    private static (IReadOnlyList<OsuListed> Maps, IReadOnlyList<string> Problems) Listed(FileInfo file)
    {
        try
        {
            using ZipArchive zip = ZipFile.OpenRead(file.FullName);
            var named = zip.Entries.Where(entry => entry.Name.EndsWith(".osu", StringComparison.OrdinalIgnoreCase))
                .GroupBy(entry => entry.FullName, StringComparer.Ordinal).ToArray();
            return ([.. named.Select(same => same.First())
                .Select(entry => OsuMapReader.List($"{file.Name}/{entry.FullName}", OsuFile.Read(Bytes(entry)))).OfType<OsuListed>()
                .OrderByDescending(map => map.Objects)],
                [.. named.Where(same => same.Skip(1).Any()).Select(same => $"{file.Name}: {same.Key} is in it {same.Count()} times, only the first is listed")]);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return ([], [$"{file.Name}: {exception.Message}"]);
        }
    }

    private static bool IsSound(string name) => SoundTypes.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    private static byte[] Bytes(ZipArchiveEntry entry)
    {
        using Stream from = entry.Open();
        using var bytes = new MemoryStream();
        from.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>
    /// The file of <paramref name="entry"/> in <paramref name="folder"/>, made unless it is there and newer than the map's file. Only the
    /// entry's own name is used, so a map can't write outside it.
    /// </summary>
    private static string Unpack(ZipArchiveEntry entry, string folder, DateTime made)
    {
        string path = Path.Combine(folder, Path.GetFileName(entry.Name));
        var there = new FileInfo(path);
        if (!there.Exists || there.Length != entry.Length || there.LastWriteTimeUtc < made)
            BinaryFile.Save(path, Bytes(entry));
        return path;
    }
}
