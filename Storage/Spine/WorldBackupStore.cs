using System;
using System.IO;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Spine;

namespace Xanadu.Storage.Spine;

/// <summary>
/// World backups on disk (<see cref="IWorldBackupStore"/>, Docs/engine.md step 6): written atomically through
/// <see cref="BinaryFile"/> at the path a file dialog picked, encoded by <see cref="WorldBackupFile"/>. The default
/// folder is <c>user://spine-worlds</c>, with names made safe as tapes' are.
/// </summary>
public sealed class WorldBackupStore : IWorldBackupStore
{
    private const string Extension = ".world";

    public string Folder => "user://spine-worlds";

    public string DefaultPath(string name)
    {
        char[] safe = [.. name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')];
        string stem = new(safe);
        string path = GamePaths.Full($"{Folder}/{(stem.Length == 0 ? "world" : stem)}{Extension}");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The dialog falls back to its own default folder; saving reports any real failure.
        }
        return path;
    }

    public (string? Path, string? Problem) Save(string path, SpineBackup backup)
    {
        try
        {
            string full = FullPath(path);
            BinaryFile.Save(full, WorldBackupFile.Write(backup));
            return (full, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return (null, exception.Message);
        }
    }

    public SpineBackup? Load(string path, out string? problem)
    {
        string full = FullPath(path);
        if (!File.Exists(full))
        {
            problem = $"no world backup {full}";
            return null;
        }
        try
        {
            problem = null;
            return WorldBackupFile.Read(File.ReadAllBytes(full));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = exception.Message;
            return null;
        }
    }

    private static string FullPath(string path)
    {
        string full = GamePaths.Full(path);
        return Path.GetExtension(full).Length == 0 ? full + Extension : full;
    }
}
