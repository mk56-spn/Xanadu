namespace Xanadu.Slang.Spine;

/// <summary>
/// The draw sort of a stream longer than a block (<see cref="SpineDrawStreamsCodegen"/>): a radix sort by one workgroup, four
/// bits a pass, lowest first. Only bits that differ between two of the stream's keys are looked at: the keys of 15,000
/// squares in one order differ in 14 of 96. What moves is a word of the key and which command it is of; the commands move once.
/// </summary>
internal static class SpineDrawRadix
{
    /// <summary>
    /// <c>_spineSortRadix(buf, sorted, scratch, n, opaque)</c>, for every thread of the group: <c>scratch</c> holds 2 n pairs.
    /// Each thread takes a run of the stream, the runs in the order of its waves and their lanes, so what a thread's digits
    /// come after is a prefix sum over its wave and the waves before it. Those are counted in the block sort's group memory,
    /// four words a wave; no wave has under four lanes.
    /// </summary>
    public static string Source => $$"""
        groupshared uint _spineSortDiffer[3];
        groupshared uint _spineSortWaves;
        void _spineSortRadix(SpineDrawCmd* buf, SpineDrawCmd* sorted, uint2* scratch, uint n, bool opaque)
        {
            uint wave = 0u, lane = 0u, lanes = WaveActiveCountBits(true), was;
            if (WaveIsFirstLane()) { _spineSortDiffer[0] = 0u; _spineSortDiffer[1] = 0u; _spineSortDiffer[2] = 0u; _spineSortWaves = 0u; }
            GroupMemoryBarrierWithGroupSync();
            if (WaveIsFirstLane()) InterlockedAdd(_spineSortWaves, 1u, wave);
            wave = WaveReadLaneFirst(wave);
            _spineSortKeys[wave].x = lanes;
            GroupMemoryBarrierWithGroupSync();
            uint waves = _spineSortWaves;
            for (uint w = 0u; w < wave; w++) lane += _spineSortKeys[w].x;
            lane += WavePrefixCountBits(true);
            uint per = (n + {{SpinePlan.SortThreads - 1}}u) / {{SpinePlan.SortThreads}}u;
            uint begin = min(lane * per, n), end = min(begin + per, n);

            uint3 one = _spineSortKeyOf(buf[0], opaque), differ = uint3(0u, 0u, 0u);
            for (uint i = begin; i < end; i++)
            {
                differ |= _spineSortKeyOf(buf[i], opaque) ^ one;
                scratch[i] = uint2(0u, i);
            }
            differ = WaveActiveBitOr(differ);
            if (WaveIsFirstLane())
                for (uint k = 0u; k < 3u; k++) InterlockedOr(_spineSortDiffer[k], differ[k], was);
            AllMemoryBarrierWithGroupSync();

            uint2* from = scratch;
            uint2* to = scratch + n;
            for (uint word = 3u; word-- > 0u;)
            {
                uint left = _spineSortDiffer[word];
                if (left == 0u) continue;
                for (uint i = begin; i < end; i++) from[i].x = _spineSortKeyOf(buf[from[i].y], opaque)[word];
                DeviceMemoryBarrierWithGroupSync();
                while (left != 0u)
                {
                    // The next four bits that differ.
                    uint4 bit = uint4(0u, 0u, 0u, 0u), use = uint4(0u, 0u, 0u, 0u);
                    for (uint b = 0u; b < 4u && left != 0u; b++) { bit[b] = firstbitlow(left); use[b] = 1u << b; left &= left - 1u; }
                    uint4 count[4] = { uint4(0u, 0u, 0u, 0u), uint4(0u, 0u, 0u, 0u), uint4(0u, 0u, 0u, 0u), uint4(0u, 0u, 0u, 0u) };
                    for (uint i = begin; i < end; i++)
                    {
                        uint d = dot((from[i].xxxx >> bit) & 1u, use);
                        count[d >> 2u][d & 3u]++;
                    }
                    uint4 at[4];
                    for (uint q = 0u; q < 4u; q++)
                    {
                        at[q] = WavePrefixSum(count[q]);
                        uint4 all = WaveActiveSum(count[q]);
                        if (WaveIsFirstLane()) _spineSortKeys[wave * 4u + q] = all;
                    }
                    GroupMemoryBarrierWithGroupSync();
                    uint smaller = 0u;
                    for (uint q = 0u; q < 4u; q++)
                    {
                        uint4 before = uint4(0u, 0u, 0u, 0u), all = uint4(0u, 0u, 0u, 0u);
                        for (uint w = 0u; w < waves; w++)
                        {
                            uint4 of = _spineSortKeys[w * 4u + q];
                            if (w < wave) before += of;
                            all += of;
                        }
                        at[q] += before + smaller + uint4(0u, all.x, all.x + all.y, all.x + all.y + all.z);
                        smaller += all.x + all.y + all.z + all.w;
                    }
                    for (uint i = begin; i < end; i++)
                    {
                        uint2 item = from[i];
                        uint d = dot((item.xxxx >> bit) & 1u, use);
                        to[at[d >> 2u][d & 3u]++] = item;
                    }
                    AllMemoryBarrierWithGroupSync();
                    uint2* swap = from; from = to; to = swap;
                }
            }
            for (uint i = begin; i < end; i++) sorted[i] = buf[from[i].y];
            DeviceMemoryBarrierWithGroupSync();
        }
        """;
}
