using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xanadu.GpuBridge;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>A scene notice for the IDE's bar or the game's log: a success, a warning (skipped unknown kinds), or an error naming the file and what was wrong.</summary>
internal readonly record struct SceneNotice(bool Ok, bool Warning, string Message);

/// <summary>
/// Carries out the scene protocol against a running world (<see cref="SpineScene"/>, Docs/xslang/spine.md §9.4i): the game's asks, read from
/// the ask outbox, and the tools' own loads and saves. <b>They are done strictly in the order they were asked for</b>, one at a time, so
/// an unload never overtakes the load before it. Files are chunked across frames both ways and read and written off the frame
/// (<see cref="SceneFileWork"/>); the game is told what came of each ask (<see cref="SceneAnswers"/>), and every failure names the file and what was
/// wrong. Scene scratch is reserved from each scene's own size.
/// </summary>
internal sealed class SceneHostSession
{
    /// <summary>Words one inbox chunk carries at most: a large file streams over several frames.</summary>
    private const int HostChunkWords = 65536;

    private static readonly InboxId<uint> SceneIn = new(SpineScene.Inbox);
    private static readonly OutboxId<uint> SceneOutbox = new(SpineScene.Outbox);
    private static readonly OutboxId<uint> RequestOutbox = new(SpineScene.RequestOutbox);
    private readonly List<SceneHostOp> _queue = [];
    private readonly List<SceneNotice> _notices = [];
    private readonly SceneAnswers _answers = new();
    private SceneHostOp? _active;
    private SpinePlan? _plan;
    private uint _seq, _lastRequest;
    private long _lastOutbox = -1;
    private SpineScene.Response? _lastResponse;
    private int _scratchWords = SpineScene.ScratchBase;
    // The active load's progress.
    private int _sentWords;
    private bool _loadStart;
    // The active streaming save's collected chunks.
    private readonly SceneSaveWriter _save = new();
    private bool _resetPending;
    // What the game's slots hold, while it is being read.
    private Task<SceneSlot[]>? _slots;

    /// <summary>The folder of this game's saved games, under the player's.</summary>
    public string SaveFolder { get; set; } = "game";

    /// <summary>Where files are read and written, when not the ones installed at start-up.</summary>
    public (ISceneStore Files, ISceneStore Saves)? Stores { get; init; }

    /// <summary>
    /// An operation waits to run or is running, its answer isn't sent, or the scene step still needs its state cleared: a paused world needs
    /// frames for it.
    /// </summary>
    public bool Busy => _active is not null || _queue.Count > 0 || _resetPending || _answers.Waiting;

    /// <summary>
    /// Whether the active load or instance has received its whole file and is validating or applying its batches into the
    /// world: the run commits these frames so the batches accumulate, even while the world is held.
    /// </summary>
    public bool Applying => _active is { Loads: true } op && _sentWords >= op.Words.Length;

    /// <summary>The scene the stack's own file was last loaded as; the IDE's SAVE SCENE writes it.</summary>
    public uint? LoadedSceneId { get; private set; }

    /// <summary>A new plan (or world) is in: pending work is dropped, ask numbers start over and scratch starts at its base.</summary>
    public void Use(SpinePlan plan)
    {
        _plan = plan;
        _queue.Clear();
        _active = null;
        _lastRequest = 0;
        _lastOutbox = -1;
        _lastResponse = null;
        _scratchWords = SpineScene.ScratchBase;
        _resetPending = false;
        _save.Reset(_scratchWords);
        _sentWords = 0;
        _answers.Use(plan);
        ReadSlots(plan);
    }

    /// <summary>
    /// The world was put back from a snapshot: cancel the scene operation in flight (and any waiting) and ask the GPU
    /// to clear its scene state, reporting the cancelled operation on the bar. The scene scratch is not part of a
    /// snapshot, so a load part-way through its batches would otherwise apply them to the restored world.
    /// </summary>
    public void Restored()
    {
        SceneHostOp? dropped = _active ?? _queue.FirstOrDefault();
        _active = null;
        _queue.Clear();
        _save.Reset(SpineScene.ScratchBase);
        _sentWords = 0;
        _lastResponse = null;
        // A plan without scenes has no state to clear, and nothing that would take the request.
        _resetPending = _plan?.Saved.SceneId is not null;
        if (dropped is { } op)
            Report(false, false, $"{Display(op)} not {(op.Save ? "saved" : op.Loads ? "loaded" : "unloaded")}: the world was restored");
    }

    /// <summary>Queues a scene file to load as the scene the file says it is.</summary>
    public void Load(SpinePlan plan, string file)
    {
        if (plan.Saved.SceneId is not null)
            Queue(new SceneHostOp { Code = SpineScene.OpLoad, Name = file, OwnScene = true });
    }

    /// <summary>Queues writing <paramref name="sceneId"/> to the named scene file; false when the plan has no scene or no store.</summary>
    public bool Save(uint sceneId, string file)
    {
        if (_plan is not { Saved.SceneId: not null } || Scenes.Store is null)
            return false;
        Queue(new SceneHostOp { Code = SpineScene.OpSave, Name = file, SceneId = sceneId });
        return true;
    }

    /// <summary>One host frame: reads asks and responses, then stages the next inbox message (a chunk or a save request).</summary>
    public void Frame(SpinePlan plan, ISpineWorld world)
    {
        if (_plan != plan)
            Use(plan);
        if (plan.Saved.SceneId is null)
            return;
        IGpuBridge bridge = world.Bridge;
        ReadOnlySpan<uint> outbox = bridge.ReadOutbox(SceneOutbox);
        ReadOnlySpan<uint> requestWords = bridge.ReadOutbox(RequestOutbox);
        long written = bridge.OutboxFrame;
        bool fresh = written >= 0 && written != _lastOutbox;
        if (fresh)
            _lastOutbox = written;
        PollRequests(plan, requestWords);
        if (_resetPending)
        {
            // Clear the GPU's scene state before any new operation's request can overwrite its inbox message.
            Write(world, SpineScene.RequestReset());
            _resetPending = false;
            return;
        }
        StartReading(plan);
        while (_active is null && _queue.Count > 0 && _queue[0].Reading is not { IsCompleted: false })
        {
            _active = _queue[0];
            _queue.RemoveAt(0);
            Begin(_active, world);
        }
        if (_active is { } op)
            Service(op, world, outbox, fresh);
        (uint done, uint all) = _active is { Loads: true } load ? ((uint)_sentWords, (uint)load.Words.Length) : (0u, 0u);
        _answers.Send(bridge, (uint)_queue.Count + (_active is null ? 0u : 1u), done, all);
        if (_slots is { IsCompletedSuccessfully: true } slots)
        {
            _answers.SendSlots(bridge, slots.Result);
            _slots = null;
        }
    }

    /// <summary>The notices made since the last call (successes, warnings, errors), in order.</summary>
    public List<SceneNotice> TakeNotices()
    {
        List<SceneNotice> taken = [.. _notices];
        _notices.Clear();
        return taken;
    }

    private void Queue(SceneHostOp op)
    {
        op.Number = ++_seq;
        _queue.Add(op);
    }

    private void ReadSlots(SpinePlan plan) =>
        _slots = _answers.Heard ? SceneFileWork.Slots(Stores?.Saves ?? Scenes.Saves, SaveFolder, plan.Saved) : null;

    private void PollRequests(SpinePlan plan, ReadOnlySpan<uint> words)
    {
        foreach (SpineScene.Request request in SpineScene.RequestsOf(words))
        {
            if (request.Number <= _lastRequest)
                continue;
            if (request.Number != _lastRequest + 1 && _lastRequest != 0)
                Report(false, true, $"scene asks {_lastRequest + 1}..{request.Number - 1} were lost (the ask ring holds {SpineScene.RequestMost}); make fewer in a frame");
            _lastRequest = request.Number;
            SceneHostOp op = new() { Code = request.Op, FileIndex = request.File, SceneId = request.SceneId };
            if (request.Op == SpineScene.OpSave)
                op.Version = request.Value;
            else
                op.ParentId = request.Value;
            uint slot = request.File & ~SpineScene.SlotBit;
            if (request.Op != SpineScene.OpUnload)
            {
                if (op.Slot ? slot >= SpineScene.Slots : slot >= (uint)plan.SceneFiles.Count)
                {
                    Report(false, false, op.Slot
                        ? $"scene ask {request.Number}: there is no slot {slot} (a game has {SpineScene.Slots})"
                        : $"scene ask {request.Number}: file #{slot} isn't declared with scene Name = \"path\";");
                    _answers.Add(op, SceneProblem.Missing);
                    continue;
                }
                op.Name = op.Slot ? SceneFileWork.SlotName(SaveFolder, slot) : plan.SceneFiles[(int)slot];
            }
            Queue(op);
        }
    }

    /// <summary>Starts reading the files of the loads that wait, except those a save or deletion before them may still change.</summary>
    private void StartReading(SpinePlan plan)
    {
        if (_active is { Loads: false })
            return;
        foreach (SceneHostOp op in _queue)
        {
            if (op.Code is SpineScene.OpSave or SpineScene.OpDeleteSlot)
                return;
            if (op.Loads)
                op.Reading ??= SceneFileWork.Read(StoreOf(op), op.Name, plan.Saved);
        }
    }

    private ISceneStore? StoreOf(SceneHostOp op) => op.Slot ? Stores?.Saves ?? Scenes.Saves : Stores?.Files ?? Scenes.Store;

    private static string Display(SceneHostOp op) =>
        op.Slot ? $"saved game {op.Name}" : op.Name.Length == 0 ? $"scene {op.SceneId}" : $"scene {op.Name}.xscene";

    /// <summary>Starts the operation now first in line; the ones that need nothing of the GPU's scene step are over at once.</summary>
    private void Begin(SceneHostOp op, ISpineWorld world)
    {
        if (op.Save)
        {
            _save.Reset(_scratchWords);
            return;
        }
        if (op.Code == SpineScene.OpUnload)
        {
            // The library deletes the scene's entities when it hears this, by now after all that was asked for before it.
            _answers.Add(op, SceneProblem.None);
            _active = null;
            return;
        }
        if (op.Code == SpineScene.OpDeleteSlot)
        {
            op.Writing = SceneFileWork.Delete(StoreOf(op), op.Name);
            return;
        }
        if (!op.Loads)
        {
            Fail(op, SceneProblem.Unknown, $"unknown operation {op.Code}");
            return;
        }
        SceneFileRead read = op.Reading!.Result;
        if (read.Problem != SceneProblem.None)
        {
            Fail(op, read.Problem, read.Why);
            return;
        }
        if (op.OwnScene)
            op.SceneId = read.SceneId;
        _sentWords = 0;
        _loadStart = true;
        Reserve(world, (uint)Math.Min(SpineScene.LoadScratchWords(op.Words.Length), int.MaxValue));
    }

    private void Fail(SceneHostOp op, SceneProblem problem, string why)
    {
        Report(false, false, $"{Display(op)} not {(op.Save ? "saved" : op.Loads ? "loaded" : "deleted")}: {why}");
        _answers.Add(op, problem);
        _active = null;
    }

    private void Service(SceneHostOp op, ISpineWorld world, ReadOnlySpan<uint> outbox, bool fresh)
    {
        if (op.Writing is { } writing)
        {
            if (writing.IsCompleted)
                Written(op, writing.Result);
            return;
        }
        SpineScene.Response? response = fresh ? SpineScene.ResponseOf(outbox) : null;
        if (response is { } r && r.Number == op.Number && r != _lastResponse)
        {
            _lastResponse = r;
            if (op.Save ? HandleSaveResponse(op, r, outbox, world) : HandleLoadResponse(op, r, world))
                return;
        }
        Stage(op, world);
    }

    /// <summary>The disk has answered: the save or deletion is over.</summary>
    private void Written(SceneHostOp op, string? problem)
    {
        if (problem is not null)
        {
            Fail(op, SceneProblem.Disk, problem);
            return;
        }
        Report(true, false, $"{Display(op)} {(op.Save ? "saved" : "deleted")}");
        _answers.Add(op, SceneProblem.None, version: op.Version);
        _active = null;
        if (op.Slot && _plan is { } plan)
            ReadSlots(plan);
    }

    /// <summary>Handles a save response; true when no more is wanted of the GPU for it.</summary>
    private bool HandleSaveResponse(SceneHostOp op, SpineScene.Response r, ReadOnlySpan<uint> outbox, ISpineWorld world)
    {
        if (_save.Handle(r, outbox, Display(op), Report, out uint scratch))
        {
            if (_save.File is { } whole)
                op.Writing = SceneFileWork.Write(StoreOf(op), op.Name, whole, op.Version);
            else
            {
                _answers.Add(op, r.IsError ? SceneAnswers.ProblemOf(r) : SceneProblem.TooBig);
                _active = null;
            }
            return true;
        }
        if (scratch > 0)
        {
            Reserve(world, scratch);
            _save.Reset(_scratchWords);
        }
        return false;
    }

    /// <summary>Handles a load response; true when the load finished (or failed).</summary>
    private bool HandleLoadResponse(SceneHostOp op, SpineScene.Response r, ISpineWorld world)
    {
        if (r.NeedsScratch)
        {
            Reserve(world, Math.Max(r.A, (uint)SpineScene.ScratchBase));
            _sentWords = 0;
            _loadStart = true;
            return false;
        }
        if (r.IsError)
        {
            Fail(op, SceneAnswers.ProblemOf(r), SpineScene.Describe(r));
            return true;
        }
        if (!r.Ok)
            return false;
        if (op.Code == SpineScene.OpLoad && _plan is { SceneFiles: [var own, ..] } && op.Name == own)
            LoadedSceneId = r.SceneId;
        Report(true, false, $"scene loaded: {Display(op)} ({r.A} entities)");
        foreach (string warning in op.Reading!.Result.Warnings)
            Report(false, true, $"{Display(op)}: {warning}");
        op.SceneId = r.SceneId;
        _answers.Add(op, SceneProblem.None, r.A, op.Reading.Result.Version);
        _active = null;
        return true;
    }

    private void Reserve(ISpineWorld world, uint words)
    {
        if (words <= (uint)_scratchWords)
            return;
        _scratchWords = (int)Math.Min(words, int.MaxValue);
        world.ReserveSceneScratch(_scratchWords);
    }

    private void Stage(SceneHostOp op, ISpineWorld world)
    {
        if (op.Save)
        {
            if (_save.NextRequest(op.Number, op.SceneId) is { } request)
                Write(world, request);
            return;
        }
        if (_sentWords < op.Words.Length)
        {
            int n = Math.Min(HostChunkWords, op.Words.Length - _sentWords);
            uint[] message = _loadStart
                ? SpineScene.RequestLoad(op.Number, op.Code, op.SceneId, op.ParentId, (uint)op.Words.Length, (uint)Math.Max(_scratchWords, SpineScene.ScratchBase), op.Words.AsSpan(0, n))
                : SpineScene.RequestChunk(op.Number, (uint)_sentWords, op.Words.AsSpan(_sentWords, n));
            _loadStart = false;
            _sentWords += n;
            Write(world, message);
        }
    }

    private static void Write(ISpineWorld world, uint[] message) =>
        message.AsSpan().CopyTo(world.Bridge.WriteInbox(SceneIn, message.Length));

    private void Report(bool ok, bool warning, string message)
    {
        if (string.IsNullOrEmpty(message))
            return;
        _notices.Add(new SceneNotice(ok, warning, message));
        if (!ok || warning)
            Console.Error.WriteLine(message);
    }
}
