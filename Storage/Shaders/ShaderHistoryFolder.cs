using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xanadu.Slang;

namespace Xanadu.Storage.Shaders;

/// <summary>
/// Local history for the shader IDE: a copy of each stack file every time a save changes it, under
/// <paramref name="root"/> (the player's <c>user://shader-history</c>, never the repo) as
/// <c>&lt;stack&gt;/&lt;file&gt;/&lt;UTC time&gt;.slang</c>; only the newest <see cref="Kept"/> copies of a file stay.
/// </summary>
public sealed class ShaderHistoryFolder(string root, Func<DateTime>? clock = null)
{
    /// <summary>How many copies of one file are kept.</summary>
    public const int Kept = 50;

    private const string Stamp = "yyyyMMdd'T'HHmmss'.'fff'Z'";
    private const string Extension = ".slang";

    private readonly Func<DateTime> _clock = clock ?? (() => DateTime.UtcNow);

    /// <summary>A copy of each file that differs from its newest one; the oldest go past <see cref="Kept"/>.</summary>
    public void Keep(string stack, IReadOnlyList<StackFile> files)
    {
        DateTime now = _clock();
        foreach (StackFile file in files)
        {
            string folder = Folder(stack, file.Name);
            List<string> copies = Copies(folder);
            if (copies.Count > 0 && File.ReadAllText(copies[0]) == file.Text)
                continue;
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, now.ToString(Stamp, CultureInfo.InvariantCulture) + Extension);
            // Two saves in one millisecond: the later one wins, the history still has a copy of it.
            File.WriteAllText(path, file.Text);
            foreach (string old in Copies(folder).Skip(Kept))
                File.Delete(old);
        }
    }

    /// <summary>The copies kept of a stack's file, newest first.</summary>
    public IReadOnlyList<FileVersion> Versions(string stack, string file) =>
    [
        .. Copies(Folder(stack, file)).Select(path => new FileVersion(stack, file, SavedAt(path), Path.GetFileName(path))),
    ];

    public string? Read(FileVersion version)
    {
        string path = Path.Combine(Folder(version.Stack, version.File), version.Id);
        return version.Id.Contains('/') || version.Id.Contains('\\') || !File.Exists(path) ? null : File.ReadAllText(path);
    }

    /// <summary>The folder a stack's file keeps its copies in: its stack's path, then its own name with its folders flattened.</summary>
    private string Folder(string stack, string file) =>
        Path.Combine(root, Path.Combine(stack.Split('/', StringSplitOptions.RemoveEmptyEntries)), file.Replace('/', '~'));

    /// <summary>A folder's copies, newest first (their names sort by time).</summary>
    private static List<string> Copies(string folder) =>
        Directory.Exists(folder)
            ? [.. Directory.EnumerateFiles(folder, "*" + Extension).OrderByDescending(Path.GetFileName, StringComparer.Ordinal)]
            : [];

    private static DateTime SavedAt(string path) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(path), Stamp, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime saved)
            ? saved
            : File.GetLastWriteTimeUtc(path);
}
