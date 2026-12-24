using System;
using System.IO;
using Xanadu.Core.Storage;
using Xanadu.Slang;

namespace Xanadu.Storage.Scenes;

/// <summary>
/// Scene files (<see cref="ISceneStore"/>): <c>Assets/Scenes/&lt;name&gt;.xscene</c> in the game folder, or the player's saved
/// games in <c>user://saves</c>.
/// </summary>
public sealed class SceneStore(string root = "Assets/Scenes") : ISceneStore
{
    private const string Extension = ".xscene";

    public bool Exists(string name) => File.Exists(FullPath(name));

    public byte[]? Read(string name)
    {
        string path = FullPath(name);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public DateTime? Written(string name)
    {
        string path = FullPath(name);
        return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
    }

    public string? Write(string name, byte[] bytes) => Try(() => BinaryFile.Save(FullPath(name), bytes));

    public string? Delete(string name) => Try(() =>
    {
        // No folder holds nothing to delete, and File.Delete takes a missing file but not a missing folder.
        if (File.Exists(FullPath(name)))
            File.Delete(FullPath(name));
    });

    /// <summary>Does <paramref name="work"/> on the disk; null, or why it refused.</summary>
    private static string? Try(Action work)
    {
        try
        {
            work();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return exception.Message;
        }
    }

    private string FullPath(string name)
    {
        string folder = Path.GetFullPath(GamePaths.Full(root));
        string path = Path.GetFullPath(Path.Combine(folder, name + Extension));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException($"scene '{name}' is outside {root}");
        return path;
    }
}
