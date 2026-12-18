using System.Collections.Generic;
using System.Linq;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Xanadu.Host;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;
using Xanadu.Ui.Systems.Ui;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// Edits survive a crash: every couple of seconds the stacks' unsaved edits (<see cref="FilesState.Edited"/>) go to the
/// store's journal when they changed, and on start-up the journal's edits come back as the stacks' unsaved edits
/// (marked, SAVE keeps them, REVERT drops them), those the disk already holds left out. Shot runs neither read nor
/// write it, so a scripted edit never reaches a real session.
/// </summary>
internal sealed class JournalSystem : BaseSystem
{
    /// <summary>How often the edits are looked at, and written when they changed.</summary>
    private const long EveryMs = 2000;

    private readonly EntityStore _store;
    private readonly ToastSystem _toasts;
    private Dictionary<string, List<StackFile>> _written = new(StringComparer.Ordinal);
    private long _due;
    private string? _problem;

    public JournalSystem(EntityStore store, ToastSystem toasts, ShaderGrid grid)
    {
        (_store, _toasts) = (store, toasts);
        // A recovery restarts the tool while the old copy still holds its journal lock: wait for it to go first.
        DeviceRecovery.WaitForParent();
        int back = Restore();
        if (back == 0)
            return;
        grid.Mark();
        toasts.Show($"Unsaved edits of {back} {(back == 1 ? "stack" : "stacks")} from the last run are back (•): SAVE keeps them, REVERT drops them", 6f);
    }

    /// <summary>The journal's edits on their stacks; how many came back.</summary>
    private int Restore()
    {
        int back = 0;
        foreach (JournalledStack held in ShaderStacks.Store.Journalled())
        {
            Entity stack = Shelf.Stack(_store, held.Stack);
            if (stack.IsNull || held.Files.Count == 0 || ChangesSystem.Same(held.Files, ShaderStacks.Store.Read(held.Stack)))
                continue;
            stack.AddRelation(new StackFiles(FilesState.Edited, held.Files));
            _written[held.Stack] = held.Files;
            back++;
        }
        return back;
    }

    protected override void OnUpdateGroup()
    {
        long now = Environment.TickCount64;
        if (now < _due)
            return;
        Keep();
    }

    /// <summary>Writes the edits now if they changed: every couple of seconds, and as the tool closes. <paramref name="force"/> writes them even if unchanged.</summary>
    public void Keep(bool force = false)
    {
        _due = Environment.TickCount64 + EveryMs;
        var edited = new Dictionary<string, List<StackFile>>(StringComparer.Ordinal);
        foreach (Entity stack in Shelf.All(_store))
        {
            if (StackFiles.Of(stack, FilesState.Edited) is { } files)
                edited[Shelf.PathOf(stack)] = files;
        }
        // Each edit makes a new list, so the same lists mean nothing moved.
        if (!force && edited.Count == _written.Count && edited.All(pair => _written.TryGetValue(pair.Key, out List<StackFile>? was) && ReferenceEquals(was, pair.Value)))
            return;

        string? problem = ShaderStacks.Store.Journal([.. edited.Select(pair => new JournalledStack(pair.Key, pair.Value))]);
        if (problem is not null && problem != _problem)
            _toasts.Show("Unsaved edits not journalled: " + problem, 4f);
        _problem = problem;
        if (problem is null)
            _written = edited;
    }
}
