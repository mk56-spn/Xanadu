using System;
using System.IO;
using Xanadu.Core.Storage;
using Xanadu.Slang;

namespace Xanadu.Storage.Scenes;

/// <summary>Scene files (<see cref="ISceneStore"/>): <c>Assets/Scenes/&lt;name&gt;.xscene</c> in the game folder.</summary>
public sealed class SceneStore(string root = "Assets/Scenes") : ISceneStore
{
    private const string Extension = ".xscene";

    public bool Exists(string name) => File.Exists(FullPath(name));

    public byte[]? Read(string name)
    {
        string path = FullPath(name);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public string? Write(string name, byte[] bytes)
    {
        try
        {
            BinaryFile.Save(FullPath(name), bytes);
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
