using System.Runtime.InteropServices;

namespace Xanadu.Spine;

/// <summary>The Spine's per-dispatch frame uniform: the clock, the step and round running, and the frame's target.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SpineFrameUniform
{
    public float Time;
    public float Dt;
    public uint FrameIndex;
    public uint CpuEnd;
    public float ScreenWidth;
    public float ScreenHeight;
    public uint Round;
    public uint BackdropBindless;
    public uint Target;
    public uint Epoch;
    public uint Step;
    public float Beat;
    public ulong Upload;
    /// <summary>What a draw stream and a mesh pair's meshlet list hold now (<see cref="SpineDrawStreams"/>).</summary>
    public uint Draws;
    public uint Meshlets;
}
