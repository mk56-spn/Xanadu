using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>
/// A place in the shader folders: a folder of stacks, or a stack. <see cref="Path"/> is as materials name it
/// (<c>Assets/Shaders/Learn/fire</c>). A <see cref="File"/> is a stack that is one <c>.xs</c> file (a Spine module), its
/// path without the extension, opened with the files it uses.
/// </summary>
public readonly record struct ShaderPlace(string Path, bool Stack, bool File);

/// <summary>A copy of a stack's file that local history kept when it was saved: <see cref="Id"/> names it to the store.</summary>
public readonly record struct FileVersion(string Stack, string File, DateTime Saved, string Id);

/// <summary>A stack's unsaved edits as the journal keeps them: its path and every one of its files as edited.</summary>
public sealed record JournalledStack(string Stack, List<StackFile> Files);

/// <summary>
/// The shader folders as the IDE works on them: every folder and stack, a stack's files, and making, moving and
/// deleting them. Storage provides it (<c>GameFiles.Install</c>); nothing else touches those files for the IDE. Paths
/// are game paths (<c>Assets/Shaders/…</c>); every change returns null, or why the disk refused.
/// </summary>
public interface IShaderStackStore
{
    /// <summary>The folder every listed place is under.</summary>
    string Root { get; }

    /// <summary>Every folder and stack under <see cref="Root"/>, the library left out, parents before children. A stack's own folders aren't listed.</summary>
    IReadOnlyList<ShaderPlace> Places();

    bool IsStack(string path);

    /// <summary>Every Spine package: each folder holding a <c>package.xsp</c>, read (Docs/xslang/spine.md §2.1).</summary>
    IReadOnlyList<ShaderPackage> Packages();

    /// <summary>The project the IDE last opened (<see cref="ShaderProject.Name"/>), kept in the player's folder; null for none yet.</summary>
    string? Project();

    /// <summary>Keeps <paramref name="name"/> as the project last opened.</summary>
    string? KeepProject(string name);

    /// <summary>How the IDE's page was last left (<c>ide.page</c>'s rows, as text), kept in the player's folder; null for none yet.</summary>
    string? Page();

    /// <summary>Keeps <paramref name="rows"/> as how the IDE's page was left.</summary>
    string? KeepPage(string rows);

    /// <summary>The Manual's pages (<c>Assets/Manual</c>): each one's name and text.</summary>
    IReadOnlyList<(string Name, string Text)> ManualPages();

    /// <summary>Goes up whenever a file under <see cref="Root"/> changes on disk, whoever changed it: when it moves, read again.</summary>
    int Changes { get; }

    /// <summary>The stack's files, those in its folders too, by name.</summary>
    List<StackFile> Read(string stack);

    /// <summary>
    /// Writes the stack's files edited since they were <paramref name="read"/> (all of them without it; its folder made if
    /// needed), deleting the ones it no longer has; refused when someone else has changed one of them on disk since.
    /// Local history keeps a copy of each file that differs from its last copy (in the player's folder, the newest few kept).
    /// </summary>
    string? Write(string stack, IReadOnlyList<StackFile> files, IReadOnlyList<StackFile>? read = null);

    /// <summary>The copies local history kept of a stack's file, newest first.</summary>
    IReadOnlyList<FileVersion> Versions(string stack, string file);

    /// <summary>A kept copy's text; null when it is gone.</summary>
    string? ReadVersion(FileVersion version);

    /// <summary>
    /// The journal: every stack with unsaved edits, as edited, kept in the player's folder against a crash, apart from any
    /// other IDE's running now. Each call replaces it whole, so a stack saved since leaves it.
    /// </summary>
    string? Journal(IReadOnlyList<JournalledStack> stacks);

    /// <summary>What the journal holds: the unsaved edits the last run left.</summary>
    IReadOnlyList<JournalledStack> Journalled();

    /// <summary>A new folder <paramref name="name"/> in <paramref name="parent"/>.</summary>
    string? MakeFolder(string parent, string name);

    /// <summary>A free name in <paramref name="folder"/> starting with <paramref name="stem"/> (<c>new_folder</c>, <c>new_folder_2</c>, …), free of folders and modules both.</summary>
    string FreePath(string folder, string stem);

    /// <summary>
    /// A new stack in <paramref name="folder"/> under a free name (<c>new_stack</c>, <c>new_stack_2</c>, …), its path
    /// in <paramref name="path"/>: in a Spine package's folder a module of that package that runs on its own, elsewhere
    /// a canvas stack's folder. Refused (the reason returned) in the Spine outside a package. With <paramref name="screen"/>
    /// the module is a UI screen's (<c>new_screen</c>).
    /// </summary>
    string? MakeStack(string folder, out string path, bool screen = false);

    /// <summary>Moves (or renames) a stack or a folder to <paramref name="to"/>; refused when it is taken.</summary>
    string? Move(string from, string to);

    /// <summary>Deletes a stack or a folder and everything in it.</summary>
    string? Delete(string path);
}

/// <summary>Where the IDE finds <see cref="IShaderStackStore"/>; every app installs one at start-up.</summary>
public static class ShaderStacks
{
    private static IShaderStackStore? _store;

    public static IShaderStackStore Store =>
        _store ?? throw new InvalidOperationException("No shader stack store: call GameFiles.Install() at start-up.");

    public static void Use(IShaderStackStore store) => _store = store;

    /// <summary>Whether a name can be a folder or a stack: letters, digits, _ and -.</summary>
    public static bool IsPlainName(string name) =>
        name.Length > 0 && name.AsSpan().IndexOfAnyExcept("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-") < 0;

    /// <summary>The last part of a path: <c>particles</c> of <c>Assets/Shaders/Lab/particles</c>.</summary>
    public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>The folder a path is in: <c>Assets/Shaders/Lab</c> of <c>Assets/Shaders/Lab/particles</c>.</summary>
    public static string FolderOf(string path) => path[..Math.Max(0, path.LastIndexOf('/'))];
}
