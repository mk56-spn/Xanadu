using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xanadu.GpuBridge;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>A scene notice for the IDE's bar or the game's log: a success, a warning (skipped unknown kinds), or an error naming the file and what was wrong.</summary>
internal readonly record struct SceneNotice(bool Ok, bool Warning, string Message);

/// <summary>
/// Carries out the scene protocol against a running world (Docs/engine.md step 5, <see cref="SpineScene"/>): host-driven
/// loads (a stack's own scene file when it starts) and saves (SAVE SCENE), and gameplay asks read from the ask outbox and
/// answered through the scene inbox with the scene files Storage holds. Files are chunked across frames both ways; every
/// failure names the file and what was wrong. Scene scratch is reserved from each scene's own size.
/// </summary>
internal sealed class SceneHostSession
{
    /// <summary>Words one inbox chunk carries at most: a large file streams over several frames.</summary>
    private const int HostChunkWords = 65536;

    private static readonly InboxId<uint> SceneIn = new(SpineScene.Inbox);
    private static readonly OutboxId<uint> SceneOutbox = new(SpineScene.Outbox);
    private static readonly OutboxId<uint> RequestOutbox = new(SpineScene.RequestOutbox);
    private readonly Queue<SceneHostOp> _queue = new();
    private readonly List<SceneNotice> _notices = [];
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

    /// <summary>A host operation waits to run or is running, or the scene step still needs its state cleared: a paused world needs frames for it.</summary>
    public bool Busy => _active is not null || _queue.Count > 0 || _resetPending;

    /// <summary>
    /// Whether the active load or instance has received its whole file and is validating or applying its batches into the
    /// world: the run commits these frames so the batches accumulate, even while the world is held.
    /// </summary>
    public bool Applying => _active is { Save: false } op && _sentWords >= op.Words.Length;

    /// <summary>The scene id of the last host-started load that finished; the IDE's SAVE SCENE writes it.</summary>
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
    }

    /// <summary>
    /// The world was put back from a snapshot: cancel the scene operation in flight (and any waiting) and ask the GPU
    /// to clear its scene state, reporting the cancelled operation on the bar. The scene scratch is not part of a
    /// snapshot, so a load part-way through its batches would otherwise apply them to the restored world.
    /// </summary>
    public void Restored()
    {
        SceneHostOp? dropped = _active;
        if (dropped is null && _queue.Count > 0)
            dropped = _queue.Peek();
        _active = null;
        _queue.Clear();
        _save.Reset(SpineScene.ScratchBase);
        _sentWords = 0;
        _lastResponse = null;
        // A plan without scenes has no state to clear, and nothing that would take the request.
        _resetPending = _plan?.Saved.SceneId is not null;
        if (dropped is { } op)
            Report(false, false, op.Save
                ? $"scene {Display(op.File)} not saved: the world was restored"
                : $"scene {Display(op.File)} not loaded: the world was restored");
    }

    /// <summary>Queues the stack's own scene file to load into a fresh world; its entities take the file's scene id.</summary>
    public void LoadMainScene(SpinePlan plan, string file)
    {
        if (plan.Saved.SceneId is null)
            return;
        if (ReadFile(plan, file, out uint[]? words, out uint sceneId, out _, out List<string> warnings))
            _queue.Enqueue(new SceneHostOp { File = file, Number = ++_seq, Code = SpineScene.OpLoad, SceneId = sceneId, DocSceneId = sceneId, Main = true, Words = words!, Warnings = warnings });
    }

    /// <summary>Queues writing <paramref name="sceneId"/> to the named scene file; false when the plan has no scene or no store.</summary>
    public bool Save(uint sceneId, string file)
    {
        if (_plan is not { Saved.SceneId: not null } || Scenes.Store is null)
            return false;
        _queue.Enqueue(new SceneHostOp { Save = true, File = file, Number = ++_seq, SceneId = sceneId });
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
        if (_active is null && _queue.Count > 0)
        {
            _active = _queue.Dequeue();
            Begin(_active, world);
        }
        if (_active is { } op)
            Service(op, world, outbox, fresh);
    }

    /// <summary>The notices made since the last call (successes, warnings, errors), in order.</summary>
    public List<SceneNotice> TakeNotices()
    {
        List<SceneNotice> taken = [.. _notices];
        _notices.Clear();
        return taken;
    }

    private void PollRequests(SpinePlan plan, ReadOnlySpan<uint> words)
    {
        foreach (SpineScene.Request request in SpineScene.RequestsOf(words))
        {
            if (request.Number <= _lastRequest)
                continue;
            if (request.Number != _lastRequest + 1 && _lastRequest != 0)
                Report(false, true, $"scene asks {_lastRequest + 1}..{request.Number - 1} were lost (the ask ring holds {SpineScene.RequestMost}); make fewer in a frame");
            _lastRequest = request.Number;
            if (request.File >= (uint)plan.SceneFiles.Count)
            {
                Report(false, false, $"scene ask {request.Number}: file #{request.File} isn't declared with scene Name = \"path\";");
                continue;
            }
            string file = plan.SceneFiles[(int)request.File];
            if (request.Op == SpineScene.OpSave)
            {
                if (!Save(request.SceneId, file))
                    Report(false, false, $"scene {Display(file)} not saved: no scene store is installed");
            }
            else if (request.Op is SpineScene.OpLoad or SpineScene.OpInstance)
            {
                if (ReadFile(plan, file, out uint[]? fileWords, out _, out _, out List<string> warnings))
                {
                    SceneHostOp op = new() { File = file, Number = ++_seq, Code = request.Op, SceneId = request.SceneId, ParentId = request.Parent, Words = fileWords!, Warnings = warnings };
                    _queue.Enqueue(op);
                }
            }
            else
                Report(false, false, $"scene {Display(file)}: ask {request.Number} has unknown operation {request.Op}");
        }
    }

    private static string Display(string file) => file + ".xscene";

    private bool ReadFile(SpinePlan plan, string file, out uint[]? words, out uint sceneId, out string? problem, out List<string> warnings)
    {
        words = null;
        sceneId = 0;
        problem = null;
        warnings = [];
        if (Scenes.Store is not { } store)
        {
            problem = $"scene {Display(file)}: no scene store is installed";
            Report(false, false, problem);
            return false;
        }
        byte[]? bytes;
        try
        {
            bytes = store.Read(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            problem = $"scene {Display(file)}: {error.Message}";
            Report(false, false, problem);
            return false;
        }
        if (bytes is null)
        {
            problem = $"scene {Display(file)}: no such scene file";
            Report(false, false, problem);
            return false;
        }
        SceneDocument document;
        try
        {
            document = SceneBinary.Read(bytes);
        }
        catch (SceneFormatException error)
        {
            problem = $"scene {Display(file)}: {error.Message}";
            Report(false, false, problem);
            return false;
        }
        warnings = SceneWarnings.Of(document, plan.Saved);
        sceneId = document.SceneId;
        words = SceneBinary.ToWords(bytes);
        return true;
    }

    private void Begin(SceneHostOp op, ISpineWorld world)
    {
        if (op.Save)
            _save.Begin(_scratchWords);
        else
        {
            _sentWords = 0;
            _loadStart = true;
            long need = SpineScene.LoadScratchWords(op.Words.Length);
            if (need > _scratchWords)
            {
                _scratchWords = (int)Math.Min(need, int.MaxValue);
                world.ReserveSceneScratch(_scratchWords);
            }
        }
    }

    private void Service(SceneHostOp op, ISpineWorld world, ReadOnlySpan<uint> outbox, bool fresh)
    {
        SpineScene.Response? response = fresh ? SpineScene.ResponseOf(outbox) : null;
        if (response is { } r && r.Number == op.Number && r != _lastResponse)
        {
            _lastResponse = r;
            if (op.Save)
            {
                if (HandleSaveResponse(op, r, outbox, world))
                    return;
            }
            else if (HandleLoadResponse(op, r, world))
                return;
        }
        Stage(op, world);
    }

    /// <summary>Handles a save response; true when the save finished (no more requests).</summary>
    private bool HandleSaveResponse(SceneHostOp op, SpineScene.Response r, ReadOnlySpan<uint> outbox, ISpineWorld world)
    {
        uint scratch = 0;
        if (_save.Handle(r, outbox, op.File, Report, out scratch))
        {
            _active = null;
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
            Report(false, false, $"scene {Display(op.File)} not loaded: {SpineScene.Describe(r)}");
            _active = null;
            return true;
        }
        if (!r.Ok)
            return false;
        if (op.Main)
            LoadedSceneId = op.DocSceneId;
        Report(true, false, $"scene loaded: {Display(op.File)} ({r.A} entities)");
        foreach (string warning in op.Warnings)
            Report(false, true, $"scene {Display(op.File)}: {warning}");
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
