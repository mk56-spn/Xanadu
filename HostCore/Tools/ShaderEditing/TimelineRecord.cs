using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// One mark of the TIMELINE: the frame and its time, <paramref name="What"/> (its row in the low 8 bits, its name's number in
/// <see cref="TimelineRecord.Names"/> above them, or for a beat its own number) and how many. The IDE's world takes it as a <c>uint4</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct TimelineMark(uint Frame, float Time, uint What, uint Count)
{
    public static uint Of(uint row, uint name) => row | name << 8;
}

/// <summary>
/// The marks of the running game's frames, oldest first. Its budget is fixed: <see cref="MostMarks"/> marks of 16 bytes
/// (4 MB, and as much again in the IDE's world) and <see cref="MostFrames"/> frames of 16 bytes (8 MB). When either is full
/// the oldest quarter goes, and <see cref="Start"/> says from when on there are marks. A mark's place counts up from 0 and
/// stays the same while the mark is kept, so the IDE's world is only sent what is new; <see cref="Edit"/> and
/// <see cref="Cut"/> tell it when marks at the end were dropped.
/// </summary>
internal sealed class TimelineRecord
{
    public const int MostMarks = 1 << 18, MostNames = 512;
    private const int MostFrames = 1 << 19;

    /// <summary>A gap of more frames than this between two that were counted starts the record again.</summary>
    private const int MostGap = 1 << 12;

    /// <summary>A frame's time, the place of its first mark, and a hash of what it did: 0 while that isn't known.</summary>
    private readonly record struct Kept(float Time, uint At, ulong Hash);

    private readonly TimelineMark[] _marks = new TimelineMark[MostMarks];
    private readonly List<Kept> _frames = [];
    private readonly Dictionary<string, uint> _numbers = [];
    private readonly List<string> _names = [];
    private uint _firstFrame;

    /// <summary>The place of the oldest mark, and the place after the newest.</summary>
    public uint First { get; private set; }
    public uint End { get; private set; }

    /// <summary>Counts the times marks were dropped from the end. The IDE's world keeps none from <see cref="Cut"/> on when it moves.</summary>
    public uint Edit { get; private set; }
    public uint Cut { get; private set; } = uint.MaxValue;

    /// <summary>The time from which on there are marks, when older ones were dropped or the record began later than the run; else null.</summary>
    public float? Start => _frames.Count > 0 && _firstFrame > 0 ? _frames[0].Time : null;

    /// <summary>What the marks are named by. <see cref="NamesNumber"/> moves whenever it changes.</summary>
    public IReadOnlyList<string> Names => _names;
    public uint NamesNumber { get; private set; }

    public TimelineMark this[uint place] => _marks[place % MostMarks];

    /// <summary>A name's number; the last one is "other" when there is no more room.</summary>
    public uint Name(string name)
    {
        if (_numbers.TryGetValue(name, out uint number))
            return number;
        if (_names.Count >= MostNames - 1)
            (name, number) = ("other", MostNames - 1);
        if (_numbers.TryGetValue(name, out uint other))
            return other;
        _names.Add(name);
        NamesNumber++;
        return _numbers[name] = (uint)_names.Count - 1;
    }

    /// <summary>Forgets everything: the run began again.</summary>
    public void Clear()
    {
        _frames.Clear();
        _names.Clear();
        _numbers.Clear();
        NamesNumber++;
        (First, End, Cut, _firstFrame) = (0, 0, 0, 0);
        Edit++;
    }

    /// <summary>Forgets <paramref name="frame"/> and all after it: the run goes another way from there.</summary>
    public void DropFrom(uint frame)
    {
        int at = (int)Math.Clamp((long)frame - _firstFrame, 0, _frames.Count);
        if (at == _frames.Count)
            return;
        End = _frames[at].At;
        _frames.RemoveRange(at, _frames.Count - at);
        Cut = Math.Min(Cut, End);
        Edit++;
    }

    /// <summary>The IDE's world has dropped what <see cref="Edit"/> says.</summary>
    public void Dropped(uint edit)
    {
        if (edit == Edit)
            Cut = uint.MaxValue;
    }

    /// <summary>
    /// Takes in a frame that ran. One that ran before and did the same (<paramref name="hash"/>) changes nothing, nor does one
    /// whose counts never came back (hash 0); one that did something else goes another way, so what followed it is dropped.
    /// </summary>
    public void Add(uint frame, float time, ReadOnlySpan<TimelineMark> marks, ulong hash)
    {
        if (_frames.Count == 0)
            _firstFrame = frame;
        long at = (long)frame - _firstFrame;
        if (at < 0)
            return;
        if (at < _frames.Count)
        {
            Kept was = _frames[(int)at];
            if (hash == 0 || was.Hash == hash || was.Hash == 0 && at < _frames.Count - 1)
                return;
            DropFrom(frame);
        }
        else if (at - _frames.Count > MostGap)
        {
            Clear();
            _firstFrame = frame;
            return;
        }
        while (_frames.Count < at)
            _frames.Add(new Kept(time, End, 0));
        MakeRoom(marks.Length);
        _frames.Add(new Kept(time, End, hash));
        foreach (TimelineMark mark in marks)
            _marks[End++ % MostMarks] = mark;
    }

    private void MakeRoom(int marks)
    {
        if (End - First + marks <= MostMarks && _frames.Count < MostFrames)
            return;
        uint from = First + MostMarks / 4;
        int frames = _frames.Count >= MostFrames ? MostFrames / 4 : 0;
        while (frames < _frames.Count && End - First + marks > MostMarks && _frames[frames].At < from)
            frames++;
        First = frames < _frames.Count ? _frames[frames].At : End;
        _frames.RemoveRange(0, frames);
        _firstFrame += (uint)frames;
    }
}
