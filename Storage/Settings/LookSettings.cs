using System.IO;
using Xanadu.Core.Diagnostics;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Settings;

namespace Xanadu.Storage.Settings;

/// <summary>
/// The tools' look on this machine (<see cref="LookBinary"/>, <c>user://look.xlk</c>): shared by the shader IDE, the
/// animator and the editor, so a look picked in one is the look of all of them.
/// </summary>
public sealed class LookSettings(string? path = null, bool persist = true)
{
    private const string DefaultPath = "user://look.xlk";
    private readonly string? _path = persist ? path ?? GamePaths.Full(DefaultPath) : null;

    /// <summary>The saved look, or null when there is none or it can't be read (the built-in look then).</summary>
    public LookFile? Load()
    {
        if (_path is null || !File.Exists(_path))
            return null;

        try
        {
            return LookBinary.Read(File.ReadAllBytes(_path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            GameLog.Warning($"Could not read the tools' look: {exception.Message}");
            return null;
        }
    }

    public void Save(LookFile look)
    {
        if (_path is null)
            return;

        try
        {
            string temporary = _path + ".tmp";
            File.WriteAllBytes(temporary, LookBinary.Write(look));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GameLog.Warning($"Could not save the tools' look: {exception.Message}");
        }
    }
}
