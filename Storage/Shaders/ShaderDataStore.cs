using System.IO;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Shaders;
using Xanadu.Slang;

namespace Xanadu.Storage.Shaders;

/// <summary>
/// Shader data files (<see cref="IShaderDataStore"/>): <c>Assets/ShaderData/&lt;name&gt;.xsd</c> in the game folder,
/// apart from the shader folders so saving data never reads as a source change. A name is a path under that folder
/// (<c>swarm/points</c>), never out of it.
/// </summary>
public sealed class ShaderDataStore(string root = "Assets/ShaderData") : IShaderDataStore
{
    private const string Extension = ".xsd";

    public ShaderDataRows? Read(string name)
    {
        string path = FullPath(name);
        if (!File.Exists(path))
            return null;
        try
        {
            return ShaderDataBinary.Read(File.ReadAllBytes(path));
        }
        catch (ShaderDataFormatException exception)
        {
            throw new InvalidDataException($"shader data {name}: {exception.Message}", exception);
        }
    }

    public string? Write(string name, ShaderDataRows rows)
    {
        try
        {
            BinaryFile.Save(FullPath(name), ShaderDataBinary.Write(rows));
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ShaderDataFormatException
                                              or ArgumentException)
        {
            return exception.Message;
        }
    }

    private string FullPath(string name)
    {
        string folder = Path.GetFullPath(GamePaths.Full(root));
        string path = Path.GetFullPath(Path.Combine(folder, name + Extension));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException($"shader data '{name}' is outside {root}");
        return path;
    }
}
