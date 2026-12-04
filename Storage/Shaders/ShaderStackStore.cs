using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Slang;

namespace Xanadu.Storage.Shaders;

/// <summary>The shader folders under <c>Assets/Shaders</c> in the game folder, for the IDE (<see cref="IShaderStackStore"/>).</summary>
public sealed class ShaderStackStore : IShaderStackStore
{
    public string Root => "Assets/Shaders";

    private const string Library = "Library";

    public IReadOnlyList<ShaderPlace> Places()
    {
        string root = GamePaths.Full(Root);
        if (!Directory.Exists(root))
            return [];
        var places = new List<ShaderPlace>();
        Walk(root, places);
        return places;
    }

    /// <summary>A folder's folders in order, each a stack (not walked into) or a folder of more.</summary>
    private void Walk(string folder, List<ShaderPlace> places)
    {
        foreach (string inner in Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal))
        {
            string path = Game(inner);
            if (path == $"{Root}/{Library}")
                continue;
            bool stack = ShaderStack.IsStack(inner);
            places.Add(new ShaderPlace(path, stack));
            if (!stack)
                Walk(inner, places);
        }
    }

    private string Game(string full) => Root + "/" + Path.GetRelativePath(GamePaths.Full(Root), full).Replace('\\', '/');

    public bool IsStack(string path) => ShaderStack.IsStack(GamePaths.Full(path));

    public List<StackFile> Read(string stack) => ShaderStack.Read(GamePaths.Full(stack));

    public string? Write(string stack, IReadOnlyList<StackFile> files) => Try(() =>
    {
        ShaderStack.Write(GamePaths.Full(stack), files);
        _history.Keep(stack, files);
    });

    /// <summary>Local history: what each save wrote, in the player's folder.</summary>
    private readonly ShaderHistoryFolder _history = new(GamePaths.Full("user://shader-history"));

    public IReadOnlyList<FileVersion> Versions(string stack, string file) => _history.Versions(stack, file);

    public string? ReadVersion(FileVersion version) => _history.Read(version);

    public string? MakeFolder(string parent, string name)
    {
        if (!ShaderStacks.IsPlainName(name))
            return $"\"{name}\" isn't a plain name (letters, digits, _ and -)";
        string full = GamePaths.Full($"{parent}/{name}");
        return Directory.Exists(full) ? $"{name} already exists" : Try(() => Directory.CreateDirectory(full));
    }

    public string FreePath(string folder, string stem)
    {
        string name = stem;
        for (int n = 2; Directory.Exists(GamePaths.Full($"{folder}/{name}")); n++)
            name = $"{stem}_{n}";
        return $"{folder}/{name}";
    }

    public string? Move(string from, string to)
    {
        if (!ShaderStacks.IsPlainName(ShaderStacks.NameOf(to)))
            return $"\"{ShaderStacks.NameOf(to)}\" isn't a plain name (letters, digits, _ and -)";
        if (!to.StartsWith(Root + "/", StringComparison.Ordinal) || to.StartsWith(from + "/", StringComparison.Ordinal))
            return $"{to} can't hold {ShaderStacks.NameOf(from)}";
        string target = GamePaths.Full(to);
        if (Directory.Exists(target))
            return $"{to[(Root.Length + 1)..]} already exists";
        return Try(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Directory.Move(GamePaths.Full(from), target);
        });
    }

    public string? Delete(string path) => Try(() => Directory.Delete(GamePaths.Full(path), recursive: true));

    private static string? Try(Action change)
    {
        try
        {
            change();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return exception.Message;
        }
    }
}
