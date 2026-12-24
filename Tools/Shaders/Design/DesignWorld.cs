using System.Collections.Generic;
using System.Linq;
using Xanadu.Core.Storage;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang.Spine;
using XSlang.Frames;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// An edit of the running world that names a scene's entities by their keys (<see cref="LiveNode.Key"/>), and its kinds by
/// their own names. <paramref name="Makes"/> is the key of what a spawn or a copy makes; without an <paramref name="Entity"/>
/// any other edit is of what the one before made.
/// </summary>
internal readonly record struct DesignRowEdit(SpineEdit Edit, uint Entity = SceneChange.None, uint Target = SceneChange.None, uint Before = SceneChange.None, uint Makes = SceneChange.None);

/// <summary>
/// The scenes' entities in the running game, for the UI section: which entity each key is (<see cref="SpineSceneWidgets"/>),
/// and the edits on their way to it. An edit waits until the entities it names are known, and those after it with it. The
/// game's edit journal (<see cref="SpineEdits"/>) undoes and redoes what was sent since the game started, a step by the group
/// its edits share; what it can't do, or was refused, has the game started again from the source (<see cref="Lost"/>).
/// </summary>
internal sealed class DesignWorld
{
    /// <summary>The shape an entity numbered by its key has, which no scene's is (<see cref="SceneBlockItem.Shape"/>).</summary>
    private const uint Live = 0x1000000;

    /// <summary>How long an edit waits for an entity the game may not have at all.</summary>
    private const long PatienceMs = 1500;

    /// <summary>How long the game is waited for to say where its widgets are, or that it has an edit, before it is started again.</summary>
    private const long SilentMs = 4000;

    /// <summary>Frames this far apart weren't the game's fault: something held the window up.</summary>
    private const long GapMs = 500;

    private readonly record struct Waiting(string Scene, uint Group, DesignRowEdit Row);

    private readonly Queue<Waiting> _waiting = new();
    private readonly Dictionary<(string Scene, uint Key), uint> _entities = [];

    /// <summary>How many edits each step sent since the game started has.</summary>
    private readonly Dictionary<uint, int> _groups = [];

    /// <summary>The field the last edit set, and in which group: another of the same is no more to undo.</summary>
    private (uint Group, string Scene, uint Key, string Kind, string Field)? _sets;

    /// <summary>The scenes as the game spawns them: their shape, and their entities' keys by number.</summary>
    private readonly Dictionary<string, (uint Shape, IReadOnlyList<uint> Keys)> _spawned = [];

    private (uint Ticket, string Scene, uint Key)? _made;
    private uint _ticket, _startedAt;
    private int? _rounds;
    private int _seen;
    private bool _numbered, _runsOn;

    /// <summary>Since when the first edit waits for an entity; 0 when it doesn't.</summary>
    private long _heldSince;

    /// <summary>When the game last said something that was waited for, and when it was last asked; 0 before.</summary>
    private long _heardAt, _askedAt;

    /// <summary>The last ticket it answered.</summary>
    private uint _answered;

    /// <summary>The game and the document may have parted: only the source puts them together again.</summary>
    public bool Lost { get; private set; }

    /// <summary>The last edit sent and still waited for: what the game shows is the document's when there is none.</summary>
    public bool Settled { get; private set; } = true;

    /// <summary>The game has other entities than its scenes: it ran on from other code, and has to start again.</summary>
    public bool Strange { get; private set; }

    /// <summary>Whether what the game has was looked at since <see cref="Start"/>.</summary>
    public bool Looked => _numbered;

    /// <summary>What was lost can't be put right now.</summary>
    public void Found() => Lost = false;

    /// <summary>The game is about to start from sources with these scenes: what was sent to the one before is in them.</summary>
    /// <param name="runsOn">It may be running already, from this code or from other.</param>
    public void Start(IEnumerable<(string Name, uint Shape, IReadOnlyList<uint> Keys)> scenes, bool runsOn)
    {
        _runsOn = runsOn;
        _waiting.Clear();
        _entities.Clear();
        _groups.Clear();
        _sets = null;
        _spawned.Clear();
        foreach ((string name, uint shape, IReadOnlyList<uint> keys) in scenes)
            _spawned[name] = (shape, keys);
        (_made, _startedAt, _rounds, _seen, _numbered, _heldSince) = (null, _ticket, null, 0, false, 0);
        (_heardAt, _askedAt) = (0, 0);
        (Lost, Strange) = (false, false);
    }

    /// <summary>The key of a widget the game has; null for one of other scenes than the source's.</summary>
    public uint? KeyOf(SceneWidget widget) => KeyOf(widget.Scene, (uint)widget.Number, widget.Shape);

    public uint? KeyOf(string scene, uint number, uint shape) =>
        !_spawned.TryGetValue(scene, out var spawned) || shape != Live && shape != spawned.Shape ? null
        : shape == Live || number >= spawned.Keys.Count ? number : spawned.Keys[(int)number];

    /// <summary>A step's edits, sent as one group once their entities are known.</summary>
    public void Do(SceneStep step, IEnumerable<DesignRowEdit> rows)
    {
        // A step that is only the source's, such as a name, has nothing to undo here.
        _groups.TryAdd(step.Group, 0);
        foreach (DesignRowEdit row in rows)
        {
            _waiting.Enqueue(new Waiting(step.Scene, step.Group, row));
            // The journal joins a group's sets of one field, as a drag of its number makes them.
            (uint, string, uint, string, string)? sets = row.Edit.Op == SpineEditOp.SetField ? (step.Group, step.Scene, row.Entity, row.Edit.Kind, row.Edit.Field) : null;
            if (sets is null || sets != _sets)
                _groups[step.Group] = _groups.GetValueOrDefault(step.Group) + 1;
            _sets = sets;
        }
    }

    /// <summary>Undoes or redoes a step in the game; one done before the game started it hasn't got.</summary>
    public void Step(SceneStep step, bool undo)
    {
        if (!_groups.TryGetValue(step.Group, out int edits))
        {
            Lost = true;
            return;
        }
        _sets = null;
        // The game may have undone none or fewer: only the first has to be done.
        for (int i = 0; i < edits; i++)
            _waiting.Enqueue(new Waiting(step.Scene, 0, new DesignRowEdit((undo ? SpineEdit.Undo(step.Group) : SpineEdit.Redo(step.Group)) with { Must = i == 0 })));
    }

    /// <summary>Each frame: takes in what the game says of its entities and its edits, and sends those that can go.</summary>
    public void Update(SpinePreview spine)
    {
        SpineEdits.Status? status = spine.Stage.Edits;
        if (_made is var (ticket, scene, key) && status is { } said && said.Ticket >= ticket && said.LastId != SpineEdit.None)
            _entities[(scene, key)] = said.LastId;
        Lost |= status is { } now && now.Missed > _startedAt && now.Missed <= _ticket;
        _rounds ??= spine.Widgets.Rounds;
        bool heard = _rounds != spine.Widgets.Rounds;
        if (heard)
        {
            _rounds = spine.Widgets.Rounds;
            foreach (SceneWidget widget in spine.Widgets.All)
                if (KeyOf(widget) is { } known)
                    _entities[(widget.Scene, known)] = widget.Entity;
            Number(spine);
        }
        while (_numbered && _waiting.TryPeek(out Waiting next) && Send(spine, next))
        {
            _waiting.Dequeue();
            _heldSince = 0;
        }
        Settled = _waiting.Count == 0 && (status?.Ticket ?? _ticket) == _ticket;
        uint answered = status?.Ticket ?? 0;
        Listen(_numbered ? Settled || _waiting.Count > 0 || answered != _answered : heard || _spawned.Values.All(s => s.Keys.Count == 0));
        _answered = answered;
    }

    /// <summary>A game that says nothing for too long has lost what it was asked.</summary>
    private void Listen(bool heard)
    {
        long now = Environment.TickCount64;
        if (heard || now - _askedAt > GapMs)
            _heardAt = now;
        _askedAt = now;
        Lost |= now - _heardAt > SilentMs;
    }

    /// <summary>Once the game has its scenes: entities whose numbers aren't their keys get them, as a copy's number is made from its original's.</summary>
    private void Number(SpinePreview spine)
    {
        // The first round may be of the game before. A game may spawn none of its file's scenes: a few rounds without any tell.
        if (_numbered || ++_seen < (spine.Widgets.All.Count > 0 || _spawned.Values.All(s => s.Keys.Count == 0) ? 2 : 5))
            return;
        Strange = _runsOn && spine.Widgets.All.GroupBy(w => w.Scene).Any(g =>
            !_spawned.TryGetValue(g.Key, out var spawned) || g.Any(w => KeyOf(w) is null) || !spawned.Keys.ToHashSet().SetEquals(g.Select(w => KeyOf(w)!.Value)));
        foreach (SceneWidget widget in spine.Widgets.All)
            if (KeyOf(widget) is { } key && key != widget.Number)
                spine.Run.Edit(SpineEdit.Renumber(widget.Entity, spine.Widgets.KindOf(SceneBlocks.NumberPrefix + widget.Scene)!, key, Live));
        _numbered = true;
    }

    /// <summary>Whether the edit is done with: sent, or given up on.</summary>
    private bool Send(SpinePreview spine, Waiting next)
    {
        (string scene, uint group, DesignRowEdit row) = next;
        SpineEdit edit = row.Edit;
        if (edit.Op is not (SpineEditOp.Undo or SpineEditOp.Redo))
        {
            string? kind = edit.Kind.Length == 0 ? "" : spine.Widgets.KindOf(edit.Kind) ?? spine.Plan?.Components.FirstOrDefault(c => c.Name == edit.Kind)?.Name
                ?? (edit.Op is SpineEditOp.AddTag or SpineEditOp.RemoveTag ? spine.Plan?.Tags.FirstOrDefault(t => t.Name == edit.Kind)?.Name : null);
            if (kind is null || !Known(scene, row.Entity, out uint entity) || !Known(scene, row.Target, out uint target) || !Known(scene, row.Before, out uint before))
            {
                if (_heldSince == 0)
                    _heldSince = Environment.TickCount64;
                if (Environment.TickCount64 - _heldSince < PatienceMs)
                    return false;
                // A scene the game doesn't show: the source has the edit, and there is nothing to see.
                _groups[group]--;
                return true;
            }
            edit = edit with
            {
                Kind = kind, Before = before, Group = group,
                Entity = row.Entity != SceneChange.None ? entity : edit.Op == SpineEditOp.Spawn ? SpineEdit.None : SpineEdit.Last,
                Target = edit.Op is SpineEditOp.Spawn or SpineEditOp.Reparent ? target : edit.Target,
                Index = edit.Op == SpineEditOp.Reparent && row.Before == SceneChange.None ? SpineEdit.Last : edit.Index,
                Number = edit.Op == SpineEditOp.Spawn ? row.Makes : edit.Number, Shape = Live, Must = true,
            };
        }

        spine.Run.Edit(edit with { Ticket = ++_ticket });
        if (row.Makes != SceneChange.None)
            _made = (_ticket, scene, row.Makes);
        return true;
    }

    /// <summary>The entity of a key: the last one made is that until the game says its id.</summary>
    private bool Known(string scene, uint key, out uint entity)
    {
        entity = SpineEdit.None;
        if (key == SceneChange.None || _entities.TryGetValue((scene, key), out entity))
            return true;
        entity = SpineEdit.Last;
        return _made is var (_, made, last) && made == scene && last == key;
    }

    /// <summary>
    /// The section closes: the game goes on with the numbers its scenes have in the source as written
    /// (<paramref name="scenes"/>), so INSPECT finds them there, and forgets the steps, which are the source's now.
    /// </summary>
    public void Leave(SpinePreview spine, IReadOnlyDictionary<string, (uint Shape, IReadOnlyList<uint> Keys)> scenes)
    {
        foreach (((string scene, uint key), uint entity) in _entities)
        {
            if (!scenes.TryGetValue(scene, out var written) || spine.Widgets.KindOf(SceneBlocks.NumberPrefix + scene) is not { } kind)
                continue;
            int number = written.Keys.ToList().IndexOf(key);
            bool stays = _spawned[scene].Shape == written.Shape && number < _spawned[scene].Keys.Count && number == key;
            if (number >= 0 && !stays)
                spine.Run.Edit(SpineEdit.Renumber(entity, kind, (uint)number, written.Shape));
        }
        if (_groups.Count > 0)
            spine.Run.Edit(SpineEdit.Forget());
        Start([], runsOn: true);
    }
}
