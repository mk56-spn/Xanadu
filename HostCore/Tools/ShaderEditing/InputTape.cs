using System.Collections.Generic;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Record and replay (Docs/xslang/spine.md §12.2): every frame a Spine world runs keeps the input it was sent and its
/// clock, from the last RESET on; a replay runs the world from RESET again on what was kept, frame for frame, then goes
/// back to the live input and keeps recording. The same plan, data files and input give the same run, up to float
/// atomics' order, which a replay shows. Recompiles keep the tape, so a replay runs the same play against edited code.
/// </summary>
internal sealed class InputTape
{
    /// <summary>Frames kept at most: over half an hour at the game's 240 Hz.</summary>
    private const int Most = 1 << 19;

    private readonly List<(SpineInputFrame Input, float Time, float Dt)> _frames = [];
    private int _played = -1;

    /// <summary>Frames kept since the last RESET.</summary>
    public int Count => _frames.Count;

    /// <summary>Whether a replay is sending what was kept (the live input waits).</summary>
    public bool Replaying => _played >= 0;

    /// <summary>Forgets the tape: a RESET starts a new run.</summary>
    public void Clear()
    {
        _frames.Clear();
        _played = -1;
    }

    /// <summary>Plays the tape from its first frame; the caller starts the world again.</summary>
    public void Replay() => _played = _frames.Count > 0 ? 0 : -1;

    /// <summary>
    /// What a frame that runs is sent: the next kept frame while replaying, else the live input and clock, kept.
    /// </summary>
    public (SpineInputFrame Input, float Time, float Dt) Next(SpineInputFrame live, float time, float dt)
    {
        if (_played >= 0 && _played < _frames.Count)
            return _frames[_played++];
        _played = -1;
        if (_frames.Count < Most)
            _frames.Add((live, time, dt));
        return (live, time, dt);
    }
}
