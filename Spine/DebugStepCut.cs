using MoonWorks.Graphics;

namespace Xanadu.Spine;

/// <summary>Optional IDE step-cut / watch point for deterministic frame debugging.</summary>
public sealed record DebugStepCut(
    int StopAtStep,
    int WatchStep = -1,
    string? WatchResource = null,
    Action<CommandBuffer, Texture>? OnWatchTarget = null);
