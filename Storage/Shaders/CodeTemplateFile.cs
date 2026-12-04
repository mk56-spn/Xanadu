using System.Collections.Generic;
using System.IO;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Shaders;
using Xanadu.Slang;

namespace Xanadu.Storage.Shaders;

/// <summary>The shader IDE's live templates, <c>Assets/Shaders/templates.txt</c> in the game folder (<see cref="ICodeTemplateStore"/>).</summary>
public sealed class CodeTemplateFile(string path = "Assets/Shaders/templates.txt") : ICodeTemplateStore
{
    public string Path => path;

    public string Text()
    {
        string full = GamePaths.Full(path);
        return File.Exists(full) ? File.ReadAllText(full) : "";
    }

    public string? Write(string text)
    {
        try
        {
            File.WriteAllText(GamePaths.Full(path), text);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
    }

    public (IReadOnlyList<CodeTemplate> Templates, IReadOnlyList<string> Problems) Read()
    {
        string full = GamePaths.Full(path);
        if (!File.Exists(full))
            return ([], [$"{path} is missing"]);
        (List<CodeTemplate> templates, List<string> problems) = CodeTemplateText.Read(File.ReadAllBytes(full));
        return (templates, problems);
    }
}
