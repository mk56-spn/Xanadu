namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Open the stack at this path (<c>Assets/Shaders/Learn/planet</c>).</summary>
internal readonly record struct OpenStack(string Path);

/// <summary>Show this file of the open stack in the code (<c>build.slang</c>, <c>cards/rules.slang</c>).</summary>
internal readonly record struct OpenStackFile(string Name);

/// <summary>Make a new stack from the template in this folder, and open it; with <see cref="Screen"/> from the one for a UI screen.</summary>
internal readonly record struct MakeStack(string Folder, bool Screen = false);

/// <summary>Make a new folder in this one.</summary>
internal readonly record struct MakeFolder(string Folder);

/// <summary>
/// A row just made, to be named: its place (a folder or stack's path), or with <see cref="File"/> that file of the
/// stack at <see cref="Path"/>. The explorer selects it and edits its name in its row.
/// </summary>
internal readonly record struct NameNew(string Path, string? File = null);

/// <summary>Give the folder or stack at <see cref="Path"/> the name <see cref="Name"/>, in the same folder.</summary>
internal readonly record struct RenamePlace(string Path, string Name);

/// <summary>Move the folder or stack at <see cref="Path"/> into the folder <see cref="Into"/>.</summary>
internal readonly record struct MovePlace(string Path, string Into);

/// <summary>Delete the folder or stack at this path, and everything in it (asked first).</summary>
internal readonly record struct DeletePlace(string Path);

/// <summary>Add a file to the open stack (the kinds of file to pick from come up over the code).</summary>
internal readonly record struct MakeStackFile;

/// <summary>Give the open stack's file <see cref="Name"/> the name <see cref="To"/>.</summary>
internal readonly record struct RenameStackFile(string Name, string To);

/// <summary>Take this file out of the open stack (asked first; saving deletes it).</summary>
internal readonly record struct RemoveStackFile(string Name);
