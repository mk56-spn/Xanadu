using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using Xanadu.Core.Storage;

namespace Xanadu.Serialisation.Spine;

/// <summary>
/// A world backup's tape frames in and out (Docs/engine.md step 6): little-endian binary, the same fields a tape file
/// keeps (input, clock, edits and tuned values per frame). Reading is bounded so a damaged file fails with
/// <see cref="InvalidDataException"/>.
/// </summary>
internal static class WorldBackupTape
{
    private const int MostFrames = 1 << 19, MostKeys = 64, MostPads = 16, MostButtons = 256, MostMoves = 4096, MostText = 256, MostEdits = 1 << 16, MostTunes = 1 << 16;

    public static byte[] Encode(IReadOnlyList<SpineBackupFrame> frames)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        w.Write(frames.Count);
        foreach (SpineBackupFrame frame in frames)
        {
            SpineBackupInput input = frame.Input;
            w.Write(frame.Time);
            w.Write(frame.Dt);
            w.Write(frame.Beat);
            w.Write(input.Keys.Length);
            foreach (uint key in input.Keys)
                w.Write(key);
            w.Write(input.Pointer.At.X);
            w.Write(input.Pointer.At.Y);
            w.Write(input.Pointer.Held);
            w.Write(input.Pointer.Wheel);
            w.Write(input.Pads.Count);
            foreach (SpineBackupGamepad pad in input.Pads)
            {
                WriteVector(w, pad.Sticks);
                w.Write(pad.Triggers.X);
                w.Write(pad.Triggers.Y);
                w.Write(pad.Held);
                w.Write(pad.Slot);
            }
            w.Write(input.Buttons.Count);
            foreach (SpineBackupButton button in input.Buttons)
            {
                w.Write(button.Pointer.X);
                w.Write(button.Pointer.Y);
                w.Write(button.Code);
                w.Write(button.Down);
                w.Write(button.Ago);
                w.Write(button.SongTime);
                w.Write(button.SongCommand);
            }
            w.Write(input.Moves.Count);
            foreach (SpineBackupMove move in input.Moves)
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
            w.Write(frame.Edits.Count);
            foreach (SpineEdit edit in frame.Edits)
                SpineEditCodec.Write(w, edit);
            w.Write(frame.Tunes.Count);
            foreach (SpineBackupTune tune in frame.Tunes)
            {
                w.Write(tune.Scalar);
                WriteVector(w, tune.Value);
            }
        }
        w.Flush();
        return stream.ToArray();
    }

    public static SpineBackupFrame[] Decode(byte[] bytes)
    {
        using var r = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.UTF8, leaveOpen: false);
        int count = Count(r, MostFrames, "tape frames");
        var frames = new SpineBackupFrame[count];
        for (int f = 0; f < count; f++)
        {
            float time = r.ReadSingle(), dt = r.ReadSingle(), beat = r.ReadSingle();
            int keyCount = Count(r, MostKeys, "input keys");
            var keys = new uint[keyCount];
            for (int k = 0; k < keyCount; k++)
                keys[k] = r.ReadUInt32();
            var pointer = new SpineBackupPointer(new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadInt32());
            int padCount = Count(r, MostPads, "pads");
            var pads = new SpineBackupGamepad[padCount];
            for (int p = 0; p < padCount; p++)
                pads[p] = new SpineBackupGamepad(ReadVector(r), new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadUInt32());
            var buttons = new SpineBackupButton[Count(r, MostButtons, "buttons")];
            for (int p = 0; p < buttons.Length; p++)
                buttons[p] = new SpineBackupButton(new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadUInt32(), r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadUInt32());
            var moves = new SpineBackupMove[Count(r, MostMoves, "moves of the pointer")];
            for (int p = 0; p < moves.Length; p++)
                moves[p] = new SpineBackupMove(new Vector2(r.ReadSingle(), r.ReadSingle()), r.ReadSingle(), r.ReadSingle(), r.ReadUInt32());
            var music = new SpineBackupMusic(r.ReadSingle(), r.ReadUInt32(), r.ReadUInt32());
            var text = new uint[Count(r, MostText, "typed characters")];
            for (int c = 0; c < text.Length; c++)
                text[c] = r.ReadUInt32();
            int editCount = Count(r, MostEdits, "edits");
            var edits = new SpineEdit[editCount];
            for (int e = 0; e < editCount; e++)
                edits[e] = SpineEditCodec.Read(r);
            int tuneCount = Count(r, MostTunes, "tunes");
            var tunes = new SpineBackupTune[tuneCount];
            for (int t = 0; t < tuneCount; t++)
                tunes[t] = new SpineBackupTune(r.ReadString(), ReadVector(r));
            frames[f] = new SpineBackupFrame(new SpineBackupInput(keys, pointer, pads, buttons, moves, music, text), time, dt, beat, edits, tunes);
        }
        if (r.BaseStream.Position != bytes.Length)
            throw new InvalidDataException("the tape holds bytes past its last frame");
        return frames;
    }

    private static int Count(BinaryReader r, int most, string what)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > most)
            throw new InvalidDataException($"implausible {what} count {count}");
        return count;
    }

    private static void WriteVector(BinaryWriter w, Vector4 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
        w.Write(v.W);
    }

    private static Vector4 ReadVector(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
}
