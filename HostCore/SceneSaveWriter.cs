using System;
using System.IO;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host;

/// <summary>
/// Collects one streaming scene save from the GPU (Docs/xslang/spine.md §9.4i): starts the save, takes each chunk from
/// the scene outbox in file order (asking for a missed chunk again with a seek), and writes the finished file through
/// Storage. The GPU captured the whole file in one frame, so the chunks are one consistent picture of the scene.
/// </summary>
internal sealed class SceneSaveWriter
{
    private uint _total, _expected, _capacity;
    private bool _started;
    private uint? _seek;
    private uint[] _file = [];
    private int _chunks;

    /// <summary>Starts a save against the scratch capacity the host has reserved.</summary>
    public void Begin(int scratchWords)
    {
        _total = 0;
        _expected = 0;
        _file = [];
        _started = false;
        _seek = null;
        _chunks = 0;
        _capacity = (uint)Math.Max(SpineScene.ScratchBase, scratchWords);
    }

    /// <summary>Forgets a begun save (more scratch was asked for, or the world was restored).</summary>
    public void Reset(int scratchWords)
    {
        _total = 0;
        _expected = 0;
        _file = [];
        _started = false;
        _seek = null;
        _chunks = 0;
        _capacity = (uint)Math.Max(SpineScene.ScratchBase, scratchWords);
    }

    /// <summary>The inbox words to send for the save's next step: its start once, a seek when a chunk was missed, else null.</summary>
    public uint[]? NextRequest(uint number, uint sceneId)
    {
        if (!_started)
        {
            _started = true;
            return SpineScene.RequestSave(number, sceneId, _capacity);
        }
        if (_seek is { } missed)
        {
            _seek = null;
            return SpineScene.RequestSaveSeek(number, missed);
        }
        return null;
    }

    /// <summary>
    /// Handles a response for the save; true when the save finished (written, or failed and reported). A scratch request
    /// returns false with <paramref name="scratchWords"/> set so the caller reserves it and restarts the save.
    /// </summary>
    public bool Handle(SpineScene.Response r, ReadOnlySpan<uint> outbox, string file, Action<bool, bool, string> report, out uint scratchWords)
    {
        scratchWords = 0;
        string shown = file + ".xscene";
        if (r.NeedsScratch)
        {
            scratchWords = Math.Max(r.A, (uint)SpineScene.ScratchBase);
            return false;
        }
        if (r.IsError)
        {
            report(false, false, $"scene {shown} not saved: {SpineScene.Describe(r)}");
            return true;
        }
        if (_total == 0)
        {
            if (r.A == 0 || r.A > SpineScene.MaxFileWords)
            {
                report(false, false, $"scene {shown} not saved: its file would be {r.A} words, past the limit {SpineScene.MaxFileWords}");
                return true;
            }
            _total = r.A;
            _file = new uint[checked((int)r.A)];
        }
        if (r.B < _expected)
            return false; // a duplicate of a chunk already copied
        if (r.B > _expected)
        {
            _seek = _expected; // a chunk was missed: ask for it again
            return false;
        }
        if (r.C == 0 || r.B + r.C > _total || SpineScene.ResponseHeaderWords + r.C > outbox.Length)
        {
            report(false, false, $"scene {shown} not saved: malformed save chunk at word {r.B}");
            return true;
        }
        for (int k = 0; k < (int)r.C; k++)
            _file[(int)(r.B + (uint)k)] = outbox[SpineScene.ResponseHeaderWords + k];
        _expected = r.B + r.C;
        _chunks++;
        if (_expected < _total)
            return false;
        byte[] bytes;
        try
        {
            _ = SceneBinary.ReadWords(_file);
            bytes = SceneBinary.ToBytes(_file);
        }
        catch (SceneFormatException error)
        {
            report(false, false, $"scene {shown} not saved: the GPU wrote an invalid scene ({error.Message})");
            return true;
        }
        if (Scenes.Store is not { } store)
            report(false, false, $"scene {shown} not saved: no scene store is installed");
        else
        {
            string? problem;
            try { problem = store.Write(file, bytes); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            { problem = error.Message; }
            report(problem is null, false, problem is null
                ? $"scene saved: {shown} ({_file.Length} words, {_chunks} chunk{(_chunks == 1 ? "" : "s")})"
                : $"scene {shown} not saved: {problem}");
        }
        return true;
    }
}
