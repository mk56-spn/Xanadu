using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Slang;

namespace Xanadu.Tools.Shaders;

/// <summary>One shipped shader stack: its folder in the game folder (how materials name it) and a short name for the list.</summary>
internal sealed record ShaderFile(string Path, string Name);

/// <summary>
/// The shader tool's only door to the disk: which stacks ship (every
/// <see cref="ShaderStack"/> folder under <c>Assets/Shaders</c> outside the
/// library, as the renderer warms them), their files, saving them, and making new ones.
/// </summary>
internal static class ShaderFiles
{
    private const string Root = "Assets/Shaders";

    public static ShaderFile[] All()
    {
        string root = GamePaths.Full(Root);
        return [.. ShaderStack.Under(root, skip: System.IO.Path.Combine(root, "Library"))
            .Select(folder => System.IO.Path.GetRelativePath(root, folder).Replace('\\', '/'))
            .Select(relative => new ShaderFile($"{Root}/{relative}", relative))];
    }

    /// <summary>
    /// The stack <c>--open=</c> names by its folder when it sits outside <c>Assets/Shaders</c> (a doc shader,
    /// <c>Assets/DocShaders/particles/4_forces</c>), so it opens as the listed ones do; none otherwise.
    /// </summary>
    public static ShaderFile[] Elsewhere(string? open) =>
        open is not null && !open.StartsWith(Root + "/", System.StringComparison.Ordinal) && ShaderStack.IsStack(GamePaths.Full(open))
            ? [new ShaderFile(open, System.IO.Path.GetFileName(open))]
            : [];

    /// <summary>
    /// Makes a new stack, one shade file (<see cref="ShaderStack.NewStack"/>), at the top of <c>Assets/Shaders</c>,
    /// named <c>new_shader</c> (then <c>new_shader_2</c>, …) so it never overwrites one; false (and
    /// the message) when the disk refuses. Rename the folder to give it a real name.
    /// </summary>
    public static bool Create(out ShaderFile? file, out string? error)
    {
        string name = "new_shader";
        for (int n = 2; Directory.Exists(GamePaths.Full($"{Root}/{name}")); n++)
            name = $"new_shader_{n}";

        file = new ShaderFile($"{Root}/{name}", name);
        if (Write(file, [ShaderStack.NewStack()], out error))
            return true;
        file = null;
        return false;
    }

    /// <summary>
    /// Gives the stack another name in its folder (<c>Lab/old</c> to <c>Lab/new</c>), moving its folder; false (and the
    /// message) when the name is taken, not a plain name, or the disk refuses.
    /// </summary>
    public static bool Rename(ShaderFile file, string name, out ShaderFile renamed, out string? error)
    {
        renamed = file;
        if (name.Length == 0 || name.IndexOfAny(['/', '\\', '.', ' ']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            error = $"\"{name}\" isn't a plain folder name (letters, digits, _ and -)";
            return false;
        }

        int slash = file.Name.LastIndexOf('/');
        string folder = slash < 0 ? "" : file.Name[..(slash + 1)];
        var moved = new ShaderFile($"{Root}/{folder}{name}", folder + name);
        if (Directory.Exists(GamePaths.Full(moved.Path)))
        {
            error = $"{moved.Name} already exists";
            return false;
        }

        try
        {
            Directory.Move(GamePaths.Full(file.Path), GamePaths.Full(moved.Path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return false;
        }

        renamed = moved;
        error = null;
        return true;
    }

    /// <summary>Deletes the stack's folder and every file in it; false (and the message) when the disk refuses.</summary>
    public static bool Delete(ShaderFile file, out string? error)
    {
        try
        {
            Directory.Delete(GamePaths.Full(file.Path), recursive: true);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return false;
        }
    }

    public static List<StackFile> Read(ShaderFile file) => ShaderStack.Read(GamePaths.Full(file.Path));

    /// <summary>Writes the files into the stack's folder, deleting the ones it no longer has; false (and the message) when the disk refuses.</summary>
    public static bool Write(ShaderFile file, IReadOnlyList<StackFile> files, out string? error)
    {
        try
        {
            ShaderStack.Write(GamePaths.Full(file.Path), files);
            error = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error = exception.Message;
            return false;
        }
    }
}
