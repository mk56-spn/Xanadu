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
    private static readonly OutboxId<uint> AskOutbox = new(SpineScene.AskOutbox);
    private readonly Queue<SceneHostOp> _queue = new();
    private readonly List<SceneNotice> _notices = [];
    private SceneHostOp? _active;
    private SpinePlan? _plan;
    private uint _seq, _lastAsk;
    private long _lastOutbox = -1;
    private SpineScene.Response? _lastResponse;
    private int _scratchWords = SpineScene.ScratchBase;
    // The active load's progress.
    private int _sentWords;
    private bool _loadStart;
    // The active streaming save's progress: chunks the GPU writes a frame at a time, matched by their offset.
    private uint _saveTotal, _saveExpected, _saveChunks, _saveCapacity;
    private bool _saveStarted;
    private uint? _saveSeek;
    private uint[] _saveFile = [];

    /// <summary>A host operation waits to run or is running: a paused world needs frames for it.</summary>
    public bool Busy => _active is not null || _queue.Count > 0;

    /// <summary>The scene id of the last host-started load that finished; the IDE's SAVE SCENE writes it.</summary>
    public uint? LoadedSceneId { get; private set; }

    /// <summary>A new plan (or world) is in: pending work is dropped, ask numbers start over and scratch starts at its base.</summary>
    public void Use(SpinePlan plan)
    {
        _plan = plan;
        _queue.Clear();
        _active = null;
        _lastAsk = 0;
        _lastOutbox = -1;
        _lastResponse = null;
        _scratchWords = SpineScene.ScratchBase;
        _saveFile = [];
        _sentWords = 0;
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
        ReadOnlySpan<uint> askWords = bridge.ReadOutbox(AskOutbox);
        long written = bridge.OutboxFrame;
        bool fresh = written >= 0 && written != _lastOutbox;
        if (fresh)
            _lastOutbox = written;
        PollAsks(plan, askWords);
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

    private void PollAsks(SpinePlan plan, ReadOnlySpan<uint> words)
    {
        foreach (SpineScene.Ask ask in SpineScene.AsksOf(words))
        {
            if (ask.Number <= _lastAsk)
                continue;
            if (ask.Number != _lastAsk + 1 && _lastAsk != 0)
                Report(false, true, $"scene asks {_lastAsk + 1}..{ask.Number - 1} were lost (the ask ring holds {SpineScene.AskMost}); make fewer in a frame");
            _lastAsk = ask.Number;
            if (ask.File >= (uint)plan.SceneFiles.Count)
            {
                Report(false, false, $"scene ask {ask.Number}: file #{ask.File} isn't declared with scene Name = \"path\";");
                continue;
            }
            string file = plan.SceneFiles[(int)ask.File];
            if (ask.Op == SpineScene.OpSave)
            {
                if (!Save(ask.SceneId, file))
                    Report(false, false, $"scene {Display(file)} not saved: no scene store is installed");
            }
            else if (ask.Op is SpineScene.OpLoad or SpineScene.OpInstance)
            {
                if (ReadFile(plan, file, out uint[]? fileWords, out _, out _, out List<string> warnings))
                {
                    SceneHostOp op = new() { File = file, Number = ++_seq, Code = ask.Op, SceneId = ask.SceneId, ParentId = ask.Parent, Words = fileWords!, Warnings = warnings };
                    _queue.Enqueue(op);
                }
            }
            else
                Report(false, false, $"scene {Display(file)}: ask {ask.Number} has unknown operation {ask.Op}");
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
        {
            _saveTotal = 0;
            _saveExpected = 0;
            _saveChunks = 0;
            _saveFile = [];
            _saveStarted = false;
            _saveSeek = null;
            _saveCapacity = (uint)Math.Max(SpineScene.ScratchBase, _scratchWords);
        }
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
        if (r.NeedsScratch)
        {
            Reserve(world, Math.Max(r.A, (uint)SpineScene.ScratchBase));
            _saveCapacity = (uint)_scratchWords;
            _saveTotal = 0;
            _saveExpected = 0;
            _saveChunks = 0;
            _saveFile = [];
            _saveStarted = false;
            _saveSeek = null;
            return false;
        }
        if (r.IsError)
        {
            Report(false, false, $"scene {Display(op.File)} not saved: {SpineScene.Describe(r)}");
            _active = null;
            return true;
        }
        if (_saveTotal == 0)
        {
            if (r.A == 0 || r.A > SpineScene.MaxFileWords)
            {
                Report(false, false, $"scene {Display(op.File)} not saved: its file would be {r.A} words, past the limit {SpineScene.MaxFileWords}");
                _active = null;
                return true;
            }
            _saveTotal = r.A;
            _saveFile = new uint[checked((int)r.A)];
        }
        if (r.B < _saveExpected)
            return false; // a duplicate of a chunk already copied
        if (r.B > _saveExpected)
        {
            _saveSeek = _saveExpected; // a chunk was missed: ask for it again
            return false;
        }
        if (r.C == 0 || r.B + r.C > _saveTotal || SpineScene.ResponseHeaderWords + r.C > outbox.Length)
        {
            Report(false, false, $"scene {Display(op.File)} not saved: malformed save chunk at word {r.B}");
            _active = null;
            return true;
        }
        for (int k = 0; k < (int)r.C; k++)
            _saveFile[(int)(r.B + (uint)k)] = outbox[SpineScene.ResponseHeaderWords + k];
        _saveExpected = r.B + r.C;
        _saveChunks++;
        if (_saveExpected < _saveTotal)
            return false;
        byte[] bytes;
        try
        {
            _ = SceneBinary.ReadWords(_saveFile);
            bytes = SceneBinary.ToBytes(_saveFile);
        }
        catch (SceneFormatException error)
        {
            Report(false, false, $"scene {Display(op.File)} not saved: the GPU wrote an invalid scene ({error.Message})");
            _active = null;
            return true;
        }
        if (Scenes.Store is not { } store)
            Report(false, false, $"scene {Display(op.File)} not saved: no scene store is installed");
        else
        {
            string? problem;
            try { problem = store.Write(op.File, bytes); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            { problem = error.Message; }
            Report(problem is null, false, problem is null
                ? $"scene saved: {Display(op.File)} ({_saveFile.Length} words, {_saveChunks} chunk{(_saveChunks == 1 ? "" : "s")})"
                : $"scene {Display(op.File)} not saved: {problem}");
        }
        _active = null;
        return true;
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
            if (!_saveStarted)
            {
                Write(world, SpineScene.RequestSave(op.Number, op.SceneId, _saveCapacity));
                _saveStarted = true;
            }
            else if (_saveSeek is { } seek)
            {
                Write(world, SpineScene.RequestSaveSeek(op.Number, seek));
                _saveSeek = null;
            }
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
