using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;
using Xanadu.Core.Storage;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>
/// Record and replay (Docs/xslang/spine.md §12.2): every frame a Spine world runs keeps the input it was sent and its
/// clock, from the last RESET on; a replay runs the world from RESET again on what was kept, frame for frame, then goes
/// back to the live input and keeps recording. The same plan, data files and input give the same run, up to float
/// atomics' order, which a replay shows. Recompiles keep the tape, so a replay runs the same play against edited code.
/// A tape saved (<see cref="Save"/>, in <see cref="Folder"/>) is a bug report as a file: the IDE and the game exe
/// replay one with <c>--tape=name</c>.
/// </summary>
internal sealed class InputTape
{
    /// <summary>Frames kept at most: over half an hour at the game's 240 Hz.</summary>
    private const int Most = 1 << 19;

    private readonly List<(SpineInputFrame Input, float Time, float Dt)> _frames = [];
    private int _played = -1;

    /// <summary>Where a replay of part of the tape stops (<see cref="ReplayTo"/>); null plays to its end.</summary>
    private int? _stopAt;

    /// <summary>Frames kept since the last RESET.</summary>
    public int Count => _frames.Count;

    /// <summary>Whether a replay is sending what was kept (the live input waits).</summary>
    public bool Replaying => _played >= 0;

    /// <summary>Forgets the tape: a RESET starts a new run.</summary>
    public void Clear()
    {
        _frames.Clear();
        _played = -1;
        _stopAt = null;
    }

    /// <summary>
    /// Plays frames <paramref name="from"/> up to (not with) <paramref name="to"/>, then drops the rest: what comes
    /// after is a new run from there (the frame ring's way back).
    /// </summary>
    public void ReplayTo(int from, int to)
    {
        _played = Math.Clamp(from, 0, _frames.Count);
        _stopAt = Math.Clamp(to, _played, _frames.Count);
    }

    /// <summary>A part replay has played up to its stop: the next frame would be live (<see cref="ReplayTo"/>).</summary>
    public bool AtStop => _played >= 0 && _stopAt is { } stop && _played >= stop;

    /// <summary>The frame the world runs next, counted from the tape's start: the replay's place, else the tape's end.</summary>
    public int Position => _played >= 0 ? _played : _frames.Count;

    /// <summary>The frame, counted from the tape's start, whose clock is <paramref name="seconds"/> before the last one run.</summary>
    public int Before(float seconds)
    {
        int last = Math.Min(Position, _frames.Count) - 1;
        if (last < 0)
            return 0;
        float at = _frames[last].Time - seconds;
        int i = last;
        while (i > 0 && _frames[i].Time > at)
            i--;
        return i;
    }

    /// <summary>Plays the tape from its first frame; the caller starts the world again.</summary>
    public void Replay() => _played = _frames.Count > 0 ? 0 : -1;

    /// <summary>
    /// What a frame that runs is sent: the next kept frame while replaying, else the live input and clock, kept.
    /// </summary>
    public (SpineInputFrame Input, float Time, float Dt) Next(SpineInputFrame live, float time, float dt)
    {
        if (_played >= 0 && _played < (_stopAt ?? _frames.Count))
            return _frames[_played++];
        if (_played >= 0 && _stopAt is { } stop)
            _frames.RemoveRange(stop, _frames.Count - stop);
        _played = -1;
        _stopAt = null;
        if (_frames.Count < Most)
            _frames.Add((live, time, dt));
        return (live, time, dt);
    }

    /// <summary>Where tapes are kept, one <c>name.tape</c> each.</summary>
    public const string Folder = "user://spine-tapes";

    /// <summary>The tape asked for at start (<c>--tape=name</c>): the first stack to run loads it and replays it.</summary>
    public static string? StartAsked { get; set; }

    private const uint Magic = 0x50415458; // "XTAP"
    private const uint Version = 1;

    /// <summary>Saves the frames kept to <paramref name="name"/>.tape; returns where, or why not.</summary>
    public (string? Path, string? Problem) Save(string name)
    {
        try
        {
            string path = PathOf(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Encode());
            return (path, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }
    }

    /// <summary>Puts <paramref name="name"/>.tape in place of the frames kept and plays it from its first; false when it can't be read.</summary>
    public bool Load(string name)
    {
        string path = PathOf(name);
        if (!File.Exists(path))
            return false;
        try
        {
            Decode(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException)
        {
            Console.Error.WriteLine($"tape {path}: {e.Message}");
            return false;
        }
        Replay();
        return true;
    }

    /// <summary>A tape's file from its name: anything but letters, digits, '-' and '_' becomes '_'.</summary>
    public static string PathOf(string name)
    {
        char[] safe = [.. name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_')];
        return GamePaths.Full($"{Folder}/{new string(safe)}.tape");
    }

    private byte[] Encode()
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write(Magic);
        w.Write(Version);
        w.Write(_frames.Count);
        foreach ((SpineInputFrame input, float time, float dt) in _frames)
        {
            w.Write(time);
            w.Write(dt);
            w.Write(input.Keys.Length);
            foreach (uint word in input.Keys)
                w.Write(word);
            w.Write(input.Pointer.At.X);
            w.Write(input.Pointer.At.Y);
            w.Write(input.Pointer.Held);
            w.Write(input.Pointer.Wheel);
            w.Write(input.Pads.Length);
            foreach (SpineGamepadRow pad in input.Pads)
            {
                w.Write(pad.Sticks.X);
                w.Write(pad.Sticks.Y);
                w.Write(pad.Sticks.Z);
                w.Write(pad.Sticks.W);
                w.Write(pad.Triggers.X);
                w.Write(pad.Triggers.Y);
                w.Write(pad.Held);
                w.Write(pad.Slot);
            }
        }
        w.Flush();
        return stream.ToArray();
    }

    private void Decode(byte[] bytes)
    {
        using var r = new BinaryReader(new MemoryStream(bytes));
        if (r.ReadUInt32() != Magic || r.ReadUInt32() != Version)
            throw new InvalidDataException("not a version 1 input tape");
        int count = r.ReadInt32();
        if (count < 0 || count > Most)
            throw new InvalidDataException($"{count} frames");
        var frames = new List<(SpineInputFrame, float, float)>(count);
        for (int f = 0; f < count; f++)
        {
            float time = r.ReadSingle(), dt = r.ReadSingle();
            uint[] keys = new uint[Math.Clamp(r.ReadInt32(), 0, 64)];
            for (int k = 0; k < keys.Length; k++)
                keys[k] = r.ReadUInt32();
            var pointer = new SpinePointerRow(new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadInt32());
            var pads = new SpineGamepadRow[Math.Clamp(r.ReadInt32(), 0, 16)];
            for (int p = 0; p < pads.Length; p++)
                pads[p] = new SpineGamepadRow(new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                    new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadUInt32());
            frames.Add((new SpineInputFrame(keys, pointer, pads), time, dt));
        }
        _frames.Clear();
        _frames.AddRange(frames);
    }
}
