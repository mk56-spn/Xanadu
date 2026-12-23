using System.IO;

namespace Xanadu.Slang;

/// <summary>
/// What the build made ahead for a first launch (Tools/Shaders' <c>--bake</c>): the compiles, plans, library modules and
/// font tables of the program's own shaders, each under the name its cache gives it, which is a hash of all it was made
/// from. So one made from anything else (an edited shader, another compiler) is never found, and is made as if there were none.
/// </summary>
public static class BakedFiles
{
    /// <summary>The folder's name beside the program.</summary>
    public const string Name = "baked";

    /// <summary>Where they are; null when the build made none.</summary>
    public static string? Folder { get; set; }

    /// <summary>The cache file at <paramref name="path"/>, else the build's of that name (kept at <paramref name="path"/> from then on); null for neither.</summary>
    public static byte[]? Read(string path)
    {
        try
        {
            if (File.Exists(path))
                return File.ReadAllBytes(path);
            if (Folder is not { } folder || Path.Combine(folder, Path.GetFileName(path)) is not { } baked || !File.Exists(baked))
                return null;
            byte[] made = File.ReadAllBytes(baked);
            Keep(path, made);
            return made;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null; // Tidied away between the two.
        }
    }

    /// <summary>Writes a cache file whole, under another name first: another launch may be reading it.</summary>
    public static void Keep(string path, byte[] made)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string writing = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(writing, made);
        File.Move(writing, path, overwrite: true);
    }
}
