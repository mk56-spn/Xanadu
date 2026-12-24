using System.Runtime.InteropServices;
using Xanadu.Slang.Spine;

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
    /// <summary>What the world's tables hold now (<see cref="SpineWorldTables"/>).</summary>
    public uint Ids;
    public uint Archs;
    public uint Commands;
    public uint ValueBytes;
    public uint Fold;
    public uint Changes;
    public uint PoolBytes;
    /// <summary>The query of the step running (<see cref="Doll1Step.Query"/>).</summary>
    public uint Query;
    /// <summary>
    /// The game's clock (<see cref="SpineStepCode"/>): the frame's time and length in its ticks, which of the frame's steps is
    /// running (0 before them, <see cref="SpineStepCode.AfterSteps"/> after), and the seconds a step is long.
    /// </summary>
    public uint Ticks;
    public uint FrameTicks;
    public uint Phase;
    public float StepLength;
    /// <summary>The frame's number (<see cref="SpineKeptFrame.Number"/>).</summary>
    public uint Frame;
    private readonly uint _pad;
}
