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
/// drops the edits and closes the editor, so a fresh one opens on the folder's files.
/// </summary>
internal sealed class ChangesSystem : BaseSystem
{
    private readonly EntityStore _store;
    private readonly ShaderToolLayout _ui;
    private readonly ShaderGrid _grid;
    private readonly CanvasRenderer _renderer;
    private bool _save, _revert;

    public ChangesSystem(EntityStore store, ShaderToolLayout ui, ShaderGrid grid, CanvasRenderer renderer)
    {
        (_store, _ui, _grid, _renderer) = (store, ui, grid, renderer);
        Entity session = Session.Of(store);
        session.AddSignalHandler<SaveStack>(_ => _save = true);
        session.AddSignalHandler<RevertStack>(_ => _revert = true);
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
        if (ShaderStacks.Store.Write(path, files) is { } error)
        {
            _ui.ShowRefusal("not saved: " + error);
            return;
        }

        stack.AddRelation(new StackFiles(FilesState.Saved, files));
        session.GetComponent<ComparedVersion>().Value = -1;
        // The thumbnail draws the file, so it compiles again from what was just written.
        _renderer.Pipelines.Reload(path);
    }

    /// <summary>Marks the stack, the bar and the grid when the files differ from the folder; only when the editor's version moved.</summary>
    private void Compare(Entity session, Entity stack)
    {
        ShaderCodeEditor code = session.GetComponent<SessionEditor>().Code!;
        ref ComparedVersion compared = ref session.GetComponent<ComparedVersion>();
        if (code.Version == compared.Value)
            return;

        compared.Value = code.Version;
        List<StackFile> files = code.Files;
        // The editor keeps files in name order, the store in its own (a module first, then what it uses).
        bool changed = !files.OrderBy(file => file.Name, StringComparer.Ordinal)
            .SequenceEqual(StackFiles.Of(stack, FilesState.Saved)!.OrderBy(file => file.Name, StringComparer.Ordinal));
        if (changed)
            stack.AddRelation(new StackFiles(FilesState.Edited, files));
        else
            StackFiles.Drop(stack, FilesState.Edited);

        _ui.ShowSaved(changed);
        UiLayout.SetDisabled(_ui.Save, !changed);
        UiLayout.SetDisabled(_ui.Revert, !changed);
        _grid.Mark();
    }
}
