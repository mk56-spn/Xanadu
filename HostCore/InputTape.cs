using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;
using Xanadu.Core.Storage;
using Xanadu.Serialisation.Spine;
using Xanadu.Spine;

namespace Xanadu.Host;

/// <summary>A plan scalar tuned by hand (the VALUES panel): what it was set to on the frame it moved, kept from then on.</summary>
internal readonly record struct SpineTune(string Scalar, Vector4 Value);

/// <summary>
/// Everything a world's frame is given: the player's input with the music's place, the clock, edits made by hand, and
/// the tuned values that changed since the frame before (every one on a run's first frame). The edits are world edits
/// (<see cref="SpineEdit"/>, Docs/engine.md step 4), rows of the world's edit inbox carried out on the GPU in order.
/// </summary>
internal sealed record SpineFrame(SpineInputFrame Input, float Time, float Dt, float Beat, SpineEdit[] Edits, SpineTune[] Tunes);

/// <summary>
/// Record and replay (Docs/xslang/spine.md §12.2): every frame a Spine world runs keeps what it was given
/// (<see cref="SpineFrame"/>), from the last RESET on; a replay runs the world from RESET again on what was kept, frame for
/// frame, then goes on live and keeps recording. The same plan, data files and input give the same run, up to float
/// atomics' order, which a replay shows. Recompiles keep the tape, so a replay runs the same play against edited code.
/// Tuned values go on it as they change (<see cref="SpineTune"/>), so a replay runs on the values the run had.
/// A tape saved (<see cref="Save"/>, in <see cref="Folder"/>) is a bug report as a file: the IDE and the game exe
/// replay one with <c>--tape=name</c>.
/// </summary>
internal sealed class InputTape
{
    /// <summary>Frames kept at most: over half an hour at the game's 240 Hz.</summary>
    private const int Most = 1 << 19;

    private readonly List<SpineFrame> _frames = [];

    /// <summary>Frames kept since the last RESET.</summary>
    public int Count => _frames.Count;

    /// <summary>Whether it keeps no more frames: the run goes on without it.</summary>
    public bool Full => _frames.Count >= Most;

    /// <summary>The frame the world runs next, counted from the tape's start: <see cref="Count"/> when it is a new one.</summary>
    public int Position { get; private set; }

    /// <summary>Whether a replay is under way: the tape plays to its end before live frames go on.</summary>
    public bool Replaying { get; private set; }

    /// <summary>The last kept frame's clock; 0 with none.</summary>
    public float End => _frames.Count > 0 ? _frames[^1].Time : 0;

    /// <summary>Counts the times another run's frames took the place of the ones kept, and the times kept frames were dropped to go another way.</summary>
    public uint Begun { get; private set; }
    public uint Branched { get; private set; }

    /// <summary>Forgets the tape: a RESET starts a new run.</summary>
    public void Clear()
    {
        _frames.Clear();
        (Position, Replaying, Begun) = (0, false, Begun + 1);
    }

    /// <summary>Plays the tape from its first frame; the caller starts the world again.</summary>
    public void Replay() => (Position, Replaying) = (0, _frames.Count > 0);

    /// <summary>
    /// The next frame is <paramref name="position"/>, as it was kept, no replay: the caller puts the world where it was before it.
    /// </summary>
    public void Go(int position) => (Position, Replaying) = (Math.Clamp(position, 0, _frames.Count), false);

    /// <summary>Drops what was kept from here on: the run goes another way.</summary>
    public void Branch()
    {
        if (Position == _frames.Count)
            return;
        _frames.RemoveRange(Position, _frames.Count - Position);
        Branched++;
    }

    /// <summary>The next kept frame, or <paramref name="live"/>, kept, at the tape's end.</summary>
    public SpineFrame Next(SpineFrame live)
    {
        if (Position < _frames.Count)
        {
            SpineFrame kept = _frames[Position++];
            Replaying &= Position < _frames.Count;
            return kept;
        }
        if (_frames.Count < Most)
        {
            _frames.Add(live);
            Position++;
        }
        return live;
    }

    /// <summary>Puts <paramref name="frame"/> in place of the last one run: it was run again with more edits.</summary>
    public void Amend(SpineFrame frame)
    {
        if (Position > 0)
            _frames[Position - 1] = frame;
    }

    /// <summary>The frame <paramref name="index"/> ran with, or null when the tape has fewer frames (a loaded world part way through).</summary>
    public SpineFrame? FrameAt(int index) => index >= 0 && index < _frames.Count ? _frames[index] : null;

    /// <summary>The clock of the frame at <paramref name="position"/> (clamped to the kept frames); 0 with none.</summary>
    public float TimeAt(int position)
    {
        if (_frames.Count == 0)
            return 0f;
        return _frames[Math.Clamp(position, 0, _frames.Count - 1)].Time;
    }

    /// <summary>The last kept frame whose clock is at or before <paramref name="seconds"/>; 0 before the first.</summary>
    public int At(double seconds)
    {
        int i = _frames.Count - 1;
        while (i > 0 && _frames[i].Time > seconds)
            i--;
        return Math.Max(i, 0);
    }

    /// <summary>
    /// The tuned values in force before frame <paramref name="position"/>: each scalar as the last frame before it that
    /// changed it set it. What a world put back at that frame runs on.
    /// </summary>
    public Dictionary<string, Vector4> TunedAt(int position)
    {
        var tuned = new Dictionary<string, Vector4>(StringComparer.Ordinal);
        for (int f = 0; f < Math.Min(position, _frames.Count); f++)
            foreach ((string scalar, Vector4 value) in _frames[f].Tunes)
                tuned[scalar] = value;
        return tuned;
    }

    /// <summary>The frames kept up to <see cref="Position"/>, for a world backup: the run that led to the world as it stands.</summary>
    public SpineBackupTape ToBackup(bool fromStart) => new(
        [.. _frames.Take(Position).Select(frame => new SpineBackupFrame(
            new SpineBackupInput([.. frame.Input.Keys],
                new SpineBackupPointer(frame.Input.Pointer.At, frame.Input.Pointer.Held, frame.Input.Pointer.Wheel),
                [.. frame.Input.Pads.Select(pad => new SpineBackupGamepad(pad.Sticks, pad.Triggers, pad.Held, pad.Slot))],
                [.. frame.Input.Buttons.Select(b => new SpineBackupButton(b.Pointer, b.Code, b.Down, b.Ago, b.SongTime, b.SongCommand))],
                [.. frame.Input.Moves.Select(m => new SpineBackupMove(m.To, m.Ago, m.SongTime, m.SongCommand))],
                new SpineBackupMusic(frame.Input.Music.Seconds, frame.Input.Music.Playing, frame.Input.Music.Seq), [.. frame.Input.Text]),
            frame.Time, frame.Dt, frame.Beat,
            frame.Edits,
            [.. frame.Tunes.Select(tune => new SpineBackupTune(tune.Scalar, tune.Value))]))],
        fromStart);

    /// <summary>Puts a backup's tape back: its frames kept and <see cref="Position"/> at their end, no replay under way.</summary>
    public void FromBackup(SpineBackupTape tape)
    {
        _frames.Clear();
        foreach (SpineBackupFrame frame in tape.Frames)
            _frames.Add(new SpineFrame(
                new SpineInputFrame([.. frame.Input.Keys],
                    new SpinePointerRow(frame.Input.Pointer.At, frame.Input.Pointer.Held, frame.Input.Pointer.Wheel),
                    [.. frame.Input.Pads.Select(pad => new SpineGamepadRow(pad.Sticks, pad.Triggers, pad.Held, pad.Slot))],
                    [.. frame.Input.Buttons.Select(b => new SpineButtonRow(b.Pointer, b.Code, b.Down, b.Ago, b.SongTime, b.SongCommand))],
                    [.. frame.Input.Moves.Select(m => new SpineMoveRow(m.To, m.Ago, m.SongTime, m.SongCommand))],
                    new SpineMusicRow(frame.Input.Music.Seconds, frame.Input.Music.Playing, frame.Input.Music.Seq), [.. frame.Input.Text]),
                frame.Time, frame.Dt, frame.Beat,
                [.. frame.Edits],
                [.. frame.Tunes.Select(tune => new SpineTune(tune.Scalar, tune.Value))]));
        (Position, Replaying, Begun) = (_frames.Count, false, Begun + 1);
    }

    /// <summary>Where tapes are kept, one <c>name.tape</c> each.</summary>
    public const string Folder = "user://spine-tapes";

    /// <summary>The tape asked for at start (<c>--tape=name</c>): the first stack to run loads it and replays it.</summary>
    public static string? StartRequested { get; set; }

    private const uint Magic = 0x50415458; // "XTAP"
    private const uint Version = 7;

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
        Begun++;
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
        foreach ((SpineInputFrame input, float time, float dt, float beat, SpineEdit[] edits, SpineTune[] tunes) in _frames)
        {
            w.Write(time);
            w.Write(dt);
            w.Write(beat);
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
            w.Write(input.Buttons.Length);
            foreach (SpineButtonRow button in input.Buttons)
            {
                w.Write(button.Pointer.X);
                w.Write(button.Pointer.Y);
                w.Write(button.Code);
                w.Write(button.Down);
                w.Write(button.Ago);
                w.Write(button.SongTime);
                w.Write(button.SongCommand);
            }
            w.Write(input.Moves.Length);
            foreach (SpineMoveRow move in input.Moves)
            {
                w.Write(move.To.X);
                w.Write(move.To.Y);
                w.Write(move.Ago);
                w.Write(move.SongTime);
                w.Write(move.SongCommand);
            }
            w.Write(input.Music.Seconds);
            w.Write(input.Music.Playing);
            w.Write(input.Music.Seq);
            w.Write(input.Text.Length);
            foreach (uint point in input.Text)
                w.Write(point);
            w.Write(edits.Length);
            foreach (SpineEdit edit in edits)
                SpineEditCodec.Write(w, edit);
            w.Write(tunes.Length);
            foreach (SpineTune tune in tunes)
            {
                w.Write(tune.Scalar);
                for (int c = 0; c < 4; c++)
                    w.Write(tune.Value[c]);
            }
        }
        w.Flush();
        return stream.ToArray();
    }

    private void Decode(byte[] bytes)
    {
        using var r = new BinaryReader(new MemoryStream(bytes));
        if (r.ReadUInt32() != Magic || r.ReadUInt32() != Version)
            throw new InvalidDataException($"not a version {Version} input tape");
        int count = r.ReadInt32();
        if (count < 0 || count > Most)
            throw new InvalidDataException($"{count} frames");
        var frames = new List<SpineFrame>(count);
        for (int f = 0; f < count; f++)
        {
            float time = r.ReadSingle(), dt = r.ReadSingle(), beat = r.ReadSingle();
            uint[] keys = new uint[Math.Clamp(r.ReadInt32(), 0, 64)];
            for (int k = 0; k < keys.Length; k++)
                keys[k] = r.ReadUInt32();
            var pointer = new SpinePointerRow(new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadInt32());
            var pads = new SpineGamepadRow[Math.Clamp(r.ReadInt32(), 0, 16)];
            for (int p = 0; p < pads.Length; p++)
                pads[p] = new SpineGamepadRow(new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                    new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadUInt32());
            var buttons = new SpineButtonRow[Math.Clamp(r.ReadInt32(), 0, 256)];
            for (int p = 0; p < buttons.Length; p++)
                buttons[p] = new SpineButtonRow(new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadUInt32());
            var moves = new SpineMoveRow[Math.Clamp(r.ReadInt32(), 0, 4096)];
            for (int p = 0; p < moves.Length; p++)
                moves[p] = new SpineMoveRow(new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadSingle(), r.ReadSingle(), r.ReadUInt32());
            var music = new SpineMusicRow(r.ReadSingle(), r.ReadUInt32(), r.ReadUInt32());
            uint[] text = new uint[Math.Clamp(r.ReadInt32(), 0, SpineTyping.Most)];
            for (int c = 0; c < text.Length; c++)
                text[c] = r.ReadUInt32();
            var edits = new SpineEdit[Math.Clamp(r.ReadInt32(), 0, 1 << 16)];
            for (int e = 0; e < edits.Length; e++)
                edits[e] = SpineEditCodec.Read(r);
            var tunes = new SpineTune[Math.Clamp(r.ReadInt32(), 0, 1 << 16)];
            for (int t = 0; t < tunes.Length; t++)
                tunes[t] = new SpineTune(r.ReadString(), new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            frames.Add(new SpineFrame(new SpineInputFrame(keys, pointer, pads, buttons, moves, music, text), time, dt, beat, edits, tunes));
        }
        _frames.Clear();
        _frames.AddRange(frames);
    }
}
