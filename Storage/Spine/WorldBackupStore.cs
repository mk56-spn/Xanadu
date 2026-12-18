using System;
using System.IO;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Spine;

namespace Xanadu.Storage.Spine;

/// <summary>
/// World backups on disk (<see cref="IWorldBackupStore"/>, Docs/engine.md step 6): one <c>.world</c> file per name under
/// <c>user://spine-worlds</c>, written atomically through <see cref="BinaryFile"/> and encoded by
/// <see cref="WorldBackupFile"/>. Names are made safe as tapes' are.
/// </summary>
public sealed class WorldBackupStore : IWorldBackupStore
{
    private const string Extension = ".world";

    public string Folder => "user://spine-worlds";

    public string PathOf(string name)
    {
        char[] safe = [.. name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')];
        string stem = new(safe);
        return GamePaths.Full($"{Folder}/{(stem.Length == 0 ? "world" : stem)}{Extension}");
    }

    public (string? Path, string? Problem) Save(string name, SpineBackup backup)
    {
        try
        {
            string path = PathOf(name);
            BinaryFile.Save(path, WorldBackupFile.Write(backup));
            return (path, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            return (null, exception.Message);
        }
    }

    public SpineBackup? Load(string name, out string? problem)
    {
        string path = PathOf(name);
        if (!File.Exists(path))
        {
            problem = $"no world backup {path}";
            return null;
        }
        try
        {
            problem = null;
            return WorldBackupFile.Read(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problem = exception.Message;
            return null;
        }
    }
}
