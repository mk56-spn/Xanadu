using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

public class SpirvAlignmentTests
{
    [Test]
    public void AnAccessIsAsAlignedAsItsOffsetsAllow()
    {
        // A list of a 32 byte element { float4 a; float b; float c; }, read at element n: a, b and c.
        uint[] words =
        [
            0x07230203, 0x00010500, 0, 20, 0,
            .. Op(71, 6, 6, 32),                    // the list's pointer type: stride 32
            .. Op(72, 5, 0, 35, 0), .. Op(72, 5, 1, 35, 16), .. Op(72, 5, 2, 35, 20),
            .. Op(22, 2, 32), .. Op(23, 3, 2, 4), .. Op(30, 5, 3, 2, 2),
            .. Op(32, 6, 5349, 5), .. Op(32, 7, 5349, 3), .. Op(32, 8, 5349, 2),
            .. Op(43, 2, 9, 0), .. Op(43, 2, 10, 1), .. Op(43, 2, 11, 2),
            .. Op(120, 6, 12, 1),                   // the list's address
            .. Op(67, 6, 13, 12, 14),               // element n
            .. Op(65, 7, 15, 13, 9), .. Op(61, 3, 16, 15, 2, 4),
            .. Op(65, 8, 17, 13, 10), .. Op(61, 2, 18, 17, 2, 4),
            .. Op(65, 8, 19, 13, 11), .. Op(62, 19, 18, 2, 4),
        ];

        byte[] marked = SpirvAlignment.Pointers(MemoryMarshal.AsBytes(words.AsSpan()).ToArray());

        Assert.That(Alignments(MemoryMarshal.Cast<byte, uint>(marked).ToArray()), Is.EqualTo(new uint[] { 16, 16, 4 }));
    }

    private static uint[] Op(int code, params uint[] arguments) => [(uint)((arguments.Length + 1) << 16 | code), .. arguments];

    private static List<uint> Alignments(uint[] words)
    {
        var found = new List<uint>();
        for (int i = 5; i < words.Length; i += (int)(words[i] >> 16))
        {
            int code = (int)(words[i] & 0xFFFF), count = (int)(words[i] >> 16);
            if (code is 61 or 62)
                found.Add(words[i + count - 1]);
        }

        return found;
    }
}
