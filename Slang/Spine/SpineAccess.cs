using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>
/// What one compute entry of a plan may read and write, by buffer slot, for the runner to put a barrier only where a
/// dispatch depends on one since the last (the device layer's barrier before every dispatch was most of a frame's
/// Spine time). Wider than the slots that order steps (<see cref="Doll1Step.ReadsSlots"/>): a slot the scan saw but
/// could not class is read and written, and <see cref="Images"/> stands for every storage or sampled image, which no
/// slot reaches.
/// </summary>
public sealed record SpineAccess(int[] Reads, int[] Writes)
{
    /// <summary>The slot standing for images: one past the plan's last buffer slot.</summary>
    public static int Images(int bdaSlotCount) => bdaSlotCount;

    /// <summary>Scans <paramref name="spirv"/>; the slots in <paramref name="ignored"/> (counted in any order) order nothing.</summary>
    public static SpineAccess Of(byte[] spirv, int bdaSlotCount, IReadOnlySet<int> ignored)
    {
        (int[] used, GraphAccess[] access) = SpirvListAccess.Scan(spirv, uniformSet: 2, bufferCount: bdaSlotCount);
        return From(used, access, spirv, bdaSlotCount, ignored);
    }

    /// <summary>Builds <see cref="SpineAccess"/> from an already-computed <see cref="SpirvListAccess.Scan"/> result.</summary>
    public static SpineAccess From(int[] used, GraphAccess[] access, byte[] spirv, int bdaSlotCount, IReadOnlySet<int> ignored)
    {
        List<int> reads = [], writes = [];
        for (int k = 0; k < used.Length; k++)
        {
            if (ignored.Contains(used[k]))
                continue;
            GraphAccess a = access[k] == 0 ? GraphAccess.ReadWrite : access[k];
            if ((a & GraphAccess.Read) != 0)
                reads.Add(used[k]);
            if ((a & GraphAccess.Write) != 0)
                writes.Add(used[k]);
        }

        if (UsesImages(spirv))
        {
            reads.Add(Images(bdaSlotCount));
            writes.Add(Images(bdaSlotCount));
        }

        return new SpineAccess([.. reads], [.. writes]);
    }

    /// <summary>Whether the module samples, reads, writes or takes a texel pointer to an image.</summary>
    private static bool UsesImages(byte[] spirv)
    {
        for (int i = 20; i + 4 <= spirv.Length;)
        {
            uint word = System.BitConverter.ToUInt32(spirv, i);
            int op = (int)(word & 0xFFFF), count = (int)(word >> 16);
            if (op is 60 or (>= 86 and <= 99) or (>= 305 and <= 317) or 320)
                return true;
            i += System.Math.Max(count, 1) * 4;
        }

        return false;
    }
}
