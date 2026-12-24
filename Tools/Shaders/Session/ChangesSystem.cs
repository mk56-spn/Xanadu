using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Core;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Rendering;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// The session's files against its folder's: each time the editor's version moves, its stack gains or loses its
/// its edited <see cref="StackFiles"/>, and the bar, SAVE, REVERT and the grid's cards show it. <see cref="SaveStack"/>
/// writes the files (a refusal said on the bar) and draws the stack's thumbnail again; <see cref="RevertStack"/>
/// drops the edits and closes the editor, so a fresh one opens on the folder's files. A change on disk from outside
/// the tool reloads the open stack, or asks first when it has unsaved edits.
/// </summary>
internal sealed class ChangesSystem : BaseSystem
{
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;
    private readonly ShaderGrid _grid;
    private readonly CanvasRenderer _renderer;
    private bool _save, _revert;

    /// <summary>The scenes' edits as last compared: written out beside the code, and whether any wait.</summary>
    private List<StackFile>? _drafted;
    private bool _waits;

    /// <summary>The store's <see cref="IShaderStackStore.Changes"/> as last read, and when it last moved.</summary>
    private int _diskSeen;
    private long _diskMoved;
    private bool _diskPending;

    /// <summary>How long the disk must stay still before it is read: an editor's save can land as several writes.</summary>
    private const long SettleMs = 200;

    public ChangesSystem(EntityStore store, ShaderToolLayout ui, ShaderGrid grid, CanvasRenderer renderer)
    {
        (_store, _ui, _grid, _renderer) = (store, ui, grid, renderer);
        Entity session = Session.Of(store);
        // What the UI section edited is written into the code first; it asks for the files then.
        session.AddSignalHandler<SaveStack>(_ => _save |= !session.Tags.Has<EditsWaiting>());
        session.AddSignalHandler<WriteStack>(_ => _save = true);
        session.AddSignalHandler<RevertStack>(_ => _revert = true);
        _diskSeen = ShaderStacks.Store.Changes;
    }

    protected override void OnUpdateGroup()
    {
        Entity session = Session.Of(_store);
        Entity stack = Session.Stack(session);
        (bool save, bool revert) = (_save, _revert);
        (_save, _revert) = (false, false);
        if (stack.IsNull || session.GetComponent<SessionEditor>().Code is null)
            return;

        if (revert)
        {
            StackFiles.Drop(stack, FilesState.Edited);
            Session.Close(session);
            _grid.Mark();
            return;
        }
        if (save)
            Save(session, stack);
        if (DiskSettled())
            FromDisk(session, stack);
        Compare(session, stack);
        // What a compare runs beside the edits: the files as last saved, a new list each time they are.
        List<StackFile> saved = StackFiles.Of(stack, FilesState.Saved)!;
        if (!ReferenceEquals(StackFiles.Of(session, FilesState.Saved), saved))
            session.AddRelation(new StackFiles(FilesState.Saved, saved));
    }

    private void Save(Entity session, Entity stack)
    {
        string path = Shelf.PathOf(stack);
        List<StackFile> files = session.GetComponent<SessionEditor>().Code!.Files;
        if (ShaderStacks.Store.Write(path, files, StackFiles.Of(stack, FilesState.Saved)) is { } error)
        {
            _ui.ShowRefusal("not saved: " + error);
            return;
        }

        stack.AddRelation(new StackFiles(FilesState.Saved, files));
        session.GetComponent<ComparedVersion>().Value = -1;
        // The thumbnail draws the file, so it compiles again from what was just written.
        _renderer.Pipelines.Reload(path);
    }

    /// <summary>True once, when the disk has changed and then stayed still for <see cref="SettleMs"/>.</summary>
    private bool DiskSettled()
    {
        int changes = ShaderStacks.Store.Changes;
        long now = Environment.TickCount64;
        if (changes != _diskSeen)
            (_diskSeen, _diskMoved, _diskPending) = (changes, now, true);
        if (!_diskPending || now - _diskMoved < SettleMs)
            return false;
        _diskPending = false;
        return true;
    }

    /// <summary>
    /// The open stack's files as the disk has them now. When they differ from the last saved, they become the saved
    /// ones and the editor takes them; over unsaved edits it asks first, and keeping the edits keeps them for SAVE.
    /// </summary>
    private void FromDisk(Entity session, Entity stack)
    {
        string path = Shelf.PathOf(stack);
        if (!ShaderStacks.Store.IsStack(path))
            return;
        List<StackFile> disk = ShaderStacks.Store.Read(path);
        if (Same(disk, StackFiles.Of(stack, FilesState.Saved)!))
            return;

        stack.AddRelation(new StackFiles(FilesState.Saved, disk));
        session.GetComponent<ComparedVersion>().Value = -1;
        _renderer.Pipelines.Reload(path);
        ShaderCodeEditor code = session.GetComponent<SessionEditor>().Code!;
        if (StackFiles.Of(stack, FilesState.Edited) is null && !session.Tags.Has<EditsWaiting>())
            code.Reload(disk);
        else
            code.RequestReload(() =>
            {
                session.EmitSignal(new DropEdits());
                StackFiles.Drop(stack, FilesState.Edited);
                code.Reload(disk);
            });
    }

    /// <summary>Whether two lists hold the same files, whatever their order (the editor keeps name order, the store its own).</summary>
    internal static bool Same(List<StackFile> a, List<StackFile> b) =>
        a.OrderBy(file => file.Name, StringComparer.Ordinal).SequenceEqual(b.OrderBy(file => file.Name, StringComparer.Ordinal));

    /// <summary>Marks the stack, the bar and the grid when the files differ from the folder; only when the editor's version moved.</summary>
    private void Compare(Entity session, Entity stack)
    {
        ShaderCodeEditor code = session.GetComponent<SessionEditor>().Code!;
        ref ComparedVersion compared = ref session.GetComponent<ComparedVersion>();
        // The scenes edited in the UI section, once written out beside the code, are part of what is unsaved.
        List<StackFile>? drafted = StackFiles.Of(session, FilesState.Drafted);
        bool waits = session.Tags.Has<EditsWaiting>();
        if (code.Version == compared.Value && ReferenceEquals(drafted, _drafted) && waits == _waits)
            return;

        (compared.Value, _drafted, _waits) = (code.Version, drafted, waits);
        List<StackFile> files = drafted ?? code.Files;
        // The editor keeps files in name order, the store in its own (a module first, then what it uses).
        bool changed = !Same(files, StackFiles.Of(stack, FilesState.Saved)!);
        if (changed)
            stack.AddRelation(new StackFiles(FilesState.Edited, files));
        else
            StackFiles.Drop(stack, FilesState.Edited);

        _ui.ShowSaved(changed || waits);
        _grid.Mark();
    }
}
