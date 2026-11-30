using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>One stack the tool knows: its folder as materials name it, and a short name for the grid.</summary>
internal sealed record ShaderFile(string Path, string Name);

/// <summary>
/// The stacks the tool knows, kept in step with the disk (<see cref="IShaderStackStore"/>) and with the thumbnail grid:
/// each stack has an index that holds for the run (a deleted one leaves its place empty), so the grid's cards and the
/// edits kept per stack stay put while others come and go. Made, renamed, moved and deleted here, the disk first.
/// </summary>
internal sealed class StackShelf(ShaderGrid grid, ShaderStills stills)
{
    private readonly List<ShaderFile?> _files = [];
    private IReadOnlyList<ShaderPlace> _places = [];

    private static IShaderStackStore Store => ShaderStacks.Store;

    /// <summary>Edited files not yet saved, by stack; a stack without an entry is as on disk. Moves and deletes carry them along.</summary>
    public Dictionary<ShaderFile, List<StackFile>> Unsaved { get; } = [];

    /// <summary>Each stack's thumbnail in the grid, by path: the explorer shows it when a stack's row is hovered.</summary>
    public Dictionary<string, Entity> Looks { get; } = new(StringComparer.Ordinal);

    /// <summary>Every folder and stack as last read from the disk.</summary>
    public IReadOnlyList<ShaderPlace> Places => _places;

    public ShaderFile this[int index] => _files[index] ?? throw new InvalidOperationException($"stack {index} was deleted");

    public int Count => _files.Count;

    /// <summary>Lists every stack under the root, and <paramref name="open"/> too when it is a stack elsewhere (a doc shader).</summary>
    public void Load(string? open)
    {
        Read();
        foreach (ShaderPlace place in _places.Where(place => place.Stack))
            Add(place.Path);
        if (open is not null && !open.StartsWith(Store.Root + "/", StringComparison.Ordinal) && Store.IsStack(open))
            Add(open);
    }

    private void Read() => _places = Store.Places();

    /// <summary>The index of the stack at this path or with this short name; -1 for none.</summary>
    public int Find(string? pathOrName) =>
        pathOrName is null ? -1 : _files.FindIndex(file => file is not null && (file.Path == pathOrName || file.Name == pathOrName));

    /// <summary>The first stack still there.</summary>
    public int First() => _files.FindIndex(file => file is not null);

    private int Add(string path)
    {
        var file = new ShaderFile(path, Short(path));
        _files.Add(file);
        grid.Add(file, LabStacks.Holds(path) ? stills.Make(_files.Count - 1, path) : null);
        Looks[path] = grid.Thumb(_files.Count - 1);
        return _files.Count - 1;
    }

    private static string Short(string path) =>
        path.StartsWith(Store.Root + "/", StringComparison.Ordinal) ? path[(Store.Root.Length + 1)..] : ShaderStacks.NameOf(path);

    /// <summary>A new stack from the template in <paramref name="folder"/>; its index, or the disk's refusal.</summary>
    public (int Index, string? Error) Make(string folder)
    {
        string path = Store.FreePath(folder, "new_shader");
        if (Store.Write(path, [ShaderStack.NewStack()]) is { } error)
            return (-1, error);
        Read();
        return (Add(path), null);
    }

    public string? MakeFolder(string folder)
    {
        string path = Store.FreePath(folder, "new_folder");
        string? error = Store.MakeFolder(folder, ShaderStacks.NameOf(path));
        Read();
        return error;
    }

    /// <summary>
    /// Moves a stack or a folder to <paramref name="to"/>; every stack under it keeps its index under its new path.
    /// The indices moved, or the disk's refusal.
    /// </summary>
    public (List<int> Moved, string? Error) Move(string from, string to)
    {
        List<int> under = Under(from);
        if (Store.Move(from, to) is { } error)
            return ([], error);
        foreach (int index in under)
        {
            ShaderFile old = this[index];
            string path = to + old.Path[from.Length..];
            _files[index] = new ShaderFile(path, Short(path));
            Looks.Remove(old.Path);
            Looks[path] = grid.Thumb(index);
            if (Unsaved.Remove(old, out List<StackFile>? kept))
                Unsaved[_files[index]!] = kept;
            grid.Retarget(index, _files[index]!, LabStacks.Holds(path));
        }

        Read();
        return (under, null);
    }

    /// <summary>Deletes a stack or a folder; the indices of the stacks that went, or the disk's refusal.</summary>
    public (List<int> Gone, string? Error) Delete(string path)
    {
        List<int> under = Under(path);
        if (Store.Delete(path) is { } error)
            return ([], error);
        foreach (int index in under)
        {
            Unsaved.Remove(this[index]);
            Looks.Remove(this[index].Path);
            _files[index] = null;
            grid.Remove(index);
        }

        Read();
        return (under, null);
    }

    /// <summary>The indices of the stacks at or under a path.</summary>
    private List<int> Under(string path) =>
    [
        .. Enumerable.Range(0, _files.Count)
            .Where(i => _files[i] is { } file && (file.Path == path || file.Path.StartsWith(path + "/", StringComparison.Ordinal))),
    ];

    /// <summary>The grid's thumbnail of a saved stack draws it again.</summary>
    public void Saved(int index, CanvasRenderer renderer)
    {
        renderer.Pipelines.Reload(this[index].Path);
        stills.Redraw(index, this[index].Path);
    }

    /// <summary>The cards' names, a dot on those with edits not yet saved.</summary>
    public void Name(Func<ShaderFile, bool> unsaved)
    {
        for (int i = 0; i < _files.Count; i++)
        {
            if (_files[i] is { } file)
                grid.Name(i, unsaved(file) ? file.Name + " •" : file.Name);
        }
    }
}
