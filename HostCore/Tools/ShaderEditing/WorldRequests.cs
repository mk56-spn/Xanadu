using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Xanadu.Core.Storage;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the IDE asks of a GPU world between its frames (<see cref="WorldRun"/>): entity edits and tuned values, each
/// put on the next frame to run (or the held one) and on the tape with it, so a replay runs on what the run had; and
/// the tuned values the world last ran on.
/// </summary>
internal sealed class WorldRequests
{
    private readonly List<SpineEdit> _edits = [];

    /// <summary>The tuned values as the panel last asked, as the world runs on them, and those moved since the last frame ran.</summary>
    private readonly Dictionary<string, Vector4> _requested = new(StringComparer.Ordinal), _set = new(StringComparer.Ordinal), _tunes = new(StringComparer.Ordinal);

    /// <summary>The tuned values the world runs on.</summary>
    public IEnumerable<SpineTune> Set => _set.Select(t => new SpineTune(t.Key, t.Value));

    /// <summary>A tuned value as the panel has it; whether it moved and goes on the next frame (only while <paramref name="runs"/>).</summary>
    public bool Tune(string scalar, Vector4 value, bool runs)
    {
        if (_requested.TryGetValue(scalar, out Vector4 was) && was == value)
            return false;
        _requested[scalar] = value;
        if (!runs)
            return false;
        _tunes[scalar] = value;
        return true;
    }

    public void Edit(SpineEdit edit) => _edits.Add(edit);

    /// <summary>A new frame past the tape's end runs on every value the panel asks that the world doesn't run on yet.</summary>
    public void Live()
    {
        foreach ((string scalar, Vector4 value) in _requested)
            if (!_set.TryGetValue(scalar, out Vector4 has) || has != value)
                _tunes.TryAdd(scalar, value);
    }

    /// <summary><paramref name="frame"/> with the edits and tunes asked since the last one ran, which it takes and <paramref name="tape"/> keeps; null with none.</summary>
    public SpineFrame? Onto(SpineFrame frame, InputTape tape)
    {
        if (_edits.Count == 0 && _tunes.Count == 0)
            return null;
        frame = frame with
        {
            Edits = [.. frame.Edits, .. _edits],
            Tunes = [.. frame.Tunes.Where(t => !_tunes.ContainsKey(t.Scalar)), .. _tunes.Select(t => new SpineTune(t.Key, t.Value))],
        };
        _edits.Clear();
        _tunes.Clear();
        tape.Amend(frame);
        return frame;
    }

    /// <summary>A frame is sent: its tuned values are what the world runs on.</summary>
    public void Sent(SpineFrame frame)
    {
        foreach ((string scalar, Vector4 value) in frame.Tunes)
            _set[scalar] = value;
    }

    /// <summary>The world was put back to a time it ran on <paramref name="tuned"/>.</summary>
    public void Put(Dictionary<string, Vector4> tuned)
    {
        _set.Clear();
        foreach ((string scalar, Vector4 value) in tuned)
            _set[scalar] = value;
    }

    /// <summary>A new run: nothing set, nothing waiting; the panel's values go on its first frame.</summary>
    public void Clear()
    {
        _edits.Clear();
        _tunes.Clear();
        _set.Clear();
    }

    /// <summary>The world started over from nothing: it runs on no tuned values.</summary>
    public void Unset() => _set.Clear();
}
