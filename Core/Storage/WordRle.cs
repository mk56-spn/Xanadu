using System;
using System.Buffers.Binary;
using System.IO;

namespace Xanadu.Core.Storage;

/// <summary>
/// A fast word-oriented run-length codec for Spine backup bytes (Docs/engine.md step 6): a world's buffers are mostly
/// zero-filled or repeated words, so whole words compress tightly with almost no CPU. Format: the original byte length
/// (u32 little endian), then tokens over 4-byte words, then any trailing 0-3 raw bytes. Tokens: 0 literal words (varint
/// count, then the words), 1 a zero run (varint count), 2 a repeated word run (varint count, then the word).
/// </summary>
public static class WordRle
{
    private const byte Literal = 0, ZeroRun = 1, RepeatWord = 2;

    public static byte[] Pack(ReadOnlySpan<byte> bytes)
    {
        int words = bytes.Length / 4;
        ReadOnlySpan<uint> src = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytes[..(words * 4)]);
        byte[] packed = new byte[5 + bytes.Length + words / 32 + 16];
        BinaryPrimitives.WriteUInt32LittleEndian(packed, (uint)bytes.Length);
        int at = 4, litStart = -1;
        for (int i = 0; i < words;)
        {
            uint word = src[i];
            if (word == 0u)
            {
                if (litStart >= 0)
                    at = WriteLiteral(ref packed, at, src, litStart, i - litStart);
                litStart = -1;
                int run = i + 1;
                while (run < words && src[run] == 0u)
                    run++;
                Ensure(ref packed, at + 6);
                packed[at++] = ZeroRun;
                at = PutVarint(packed, at, (uint)(run - i));
                i = run;
                continue;
            }
            int same = i + 1;
            while (same < words && src[same] == word)
                same++;
            if (same - i >= 2)
            {
                if (litStart >= 0)
                    at = WriteLiteral(ref packed, at, src, litStart, i - litStart);
                litStart = -1;
                Ensure(ref packed, at + 10);
                packed[at++] = RepeatWord;
                at = PutVarint(packed, at, (uint)(same - i));
                BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(at, 4), word);
                at += 4;
                i = same;
                continue;
            }
            if (litStart < 0)
                litStart = i;
            i++;
        }
        if (litStart >= 0)
            at = WriteLiteral(ref packed, at, src, litStart, words - litStart);
        int tail = bytes.Length - words * 4;
        if (tail > 0)
        {
            Ensure(ref packed, at + tail);
            bytes[^tail..].CopyTo(packed.AsSpan(at));
            at += tail;
        }
        if (at != packed.Length)
            Array.Resize(ref packed, at);
        return packed;
    }

    public static byte[] Unpack(ReadOnlySpan<byte> packed)
    {
        if (packed.Length < 4)
            throw new InvalidDataException("packed bytes have no length header");
        int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(packed);
        if (length < 0)
            throw new InvalidDataException("packed bytes claim an impossible length");
        byte[] bytes = new byte[length];
        int words = length / 4;
        Span<uint> dst = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytes.AsSpan(0, words * 4));
        int at = 4, done = 0;
        while (done < words)
        {
            if (at >= packed.Length)
                throw new InvalidDataException("packed bytes end in the middle of their tokens");
            byte token = packed[at++];
            uint count = GetVarint(packed, ref at);
            if (count > (uint)(words - done))
                throw new InvalidDataException("packed bytes run past their length");
            switch (token)
            {
                case Literal:
                {
                    int bytesLen = (int)count * 4;
                    if (at + bytesLen > packed.Length)
                        throw new InvalidDataException("packed literal runs past the data");
                    packed.Slice(at, bytesLen).CopyTo(bytes.AsSpan(done * 4));
                    at += bytesLen;
                    break;
                }
                case ZeroRun:
                    break;
                case RepeatWord:
                {
                    if (at + 4 > packed.Length)
                        throw new InvalidDataException("packed repeat has no word");
                    uint word = BinaryPrimitives.ReadUInt32LittleEndian(packed[at..]);
                    at += 4;
                    dst.Slice(done, (int)count).Fill(word);
                    break;
                }
                default:
                    throw new InvalidDataException($"packed bytes have an unknown token {token}");
            }
            done += (int)count;
        }
        int tail = length - words * 4;
        if (tail > 0)
        {
            if (at + tail > packed.Length)
                throw new InvalidDataException("packed bytes are missing their tail");
            packed.Slice(at, tail).CopyTo(bytes.AsSpan(words * 4));
        }
        return bytes;
    }

    private static int WriteLiteral(ref byte[] packed, int at, ReadOnlySpan<uint> src, int start, int count)
    {
        Ensure(ref packed, at + 6 + count * 4);
        packed[at++] = Literal;
        at = PutVarint(packed, at, (uint)count);
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(src.Slice(start, count)).CopyTo(packed.AsSpan(at));
        return at + count * 4;
    }

    private static void Ensure(ref byte[] packed, int needed)
    {
        if (needed > packed.Length)
            Array.Resize(ref packed, Math.Max(needed, packed.Length * 2));
    }

    private static int PutVarint(byte[] buffer, int at, uint value)
    {
        while (value >= 0x80u)
        {
            buffer[at++] = (byte)(value | 0x80u);
            value >>= 7;
        }
        buffer[at++] = (byte)value;
        return at;
    }

    private static uint GetVarint(ReadOnlySpan<byte> data, ref int at)
    {
        uint value = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            if (at >= data.Length)
                throw new InvalidDataException("packed varint is cut short");
            byte next = data[at++];
            value |= (uint)(next & 0x7F) << shift;
            if ((next & 0x80) == 0)
                return value;
        }
        throw new InvalidDataException("packed varint is malformed");
    }
}
