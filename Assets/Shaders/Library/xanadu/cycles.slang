// xanadu.cycles: where inside a shader the time goes, by the GPU's own clock. Time stretches of a pass with a Lap, add
// them up in a list the stack declares as
//
//     [Reported] [Size(16)] List<uint> laps;
//
// and `XANADU_GPU_TIMES=1` prints each slot's thousands of cycles a frame under the GPU times (Rendering/GpuLaps.cs).
// Keep a total per thread and add it once, at the end: the add itself costs cycles.
//
//     Lap lap = Lap.start();
//     … the first part …
//     uint first = lap.next();
//     … the second …
//     uint second = lap.next();
//     add(laps, 0, first);
//     add(laps, 1, second);
//
// A slot only ever added to is a time; add 1 to count calls. Remove the laps once you know: they aren't free.
module cycles;

/// This core's cycle counter (the low 32 bits): only differences mean anything, and only within one thread.
public uint cycleCount()
{
    uint2 now = spirv_asm
    {
        OpCapability ShaderClockKHR;
        OpExtension "SPV_KHR_shader_clock";
        result:$$uint2 = OpReadClockKHR $(uint(3)); // Scope Subgroup
    };
    return now.x;
}

/// A running timer: each `next()` gives the cycles since the last one.
public struct Lap
{
    uint at;

    public static Lap start()
    {
        Lap lap;
        lap.at = cycleCount();
        return lap;
    }

    [mutating]
    public uint next()
    {
        uint now = cycleCount();
        uint spent = now - at;
        at = now;
        return spent;
    }
};
