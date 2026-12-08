using System;
using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Rendering.Spine;

/// <summary>
/// Host-level owner of the 3-Doll Matryoshka Spine: holds the <see cref="GpuBridgeChannel"/>
/// and active <see cref="SpineRunner"/>, supporting live hot-reload of XSlang modules.
/// </summary>
public sealed class SpineHost(GraphicsDevice device) : IDisposable
{
    private readonly GraphicsDevice _device = device;
    private readonly GpuBridgeChannel _channel = new();
    private SpineRunner? _runner;

    /// <summary>The sole CPU-&gt;GPU / GPU-&gt;CPU bridge interface exposed to CPU ECS systems.</summary>
    public IGpuBridge Bridge => _channel;

    /// <summary>True when a compiled <see cref="SpinePlan"/> is currently loaded.</summary>
    public bool Active => _runner is not null;

    /// <summary>Loads or replaces the active <see cref="SpinePlan"/> (hot-reloadable).</summary>
    public void Load(SpinePlan plan)
    {
        _runner?.Dispose();
        _runner = new SpineRunner(_device, plan, _channel);
    }

    /// <summary>Compiles XSlang sources + transitive <c>use</c> modules and swaps them in live.</summary>
    public SpinePlan LoadSources(IEnumerable<(string Label, string Text)> files, params string[] moduleDirs)
    {
        SpinePlan plan = SpineModules.CompileWithImports(files, moduleDirs);
        Load(plan);
        return plan;
    }

    /// <summary>Compiles and loads the full Xanadu engine Spine (ui2d, canvas, particles, timeline, rig, screen_mips).</summary>
    public SpinePlan LoadEngine(string spineRoot)
    {
        const string engineEntry = """
            use ui2d;
            use ui2d_panel;
            use engine.canvas;
            use engine.canvas.frag;
            use engine.particles;
            use engine.particles.frag;
            use engine.timeline;
            use engine.timeline.frag;
            use engine.rig;
            use engine.rig.frag;
            use engine.screen_mips;
            """;
        return LoadSources([("engine_spine.xs", engineEntry)], spineRoot);
    }

    /// <summary>Executes one Spine frame if a plan is loaded.</summary>
    public void RunFrame(
        CommandBuffer cmd,
        Texture target,
        long frameIndex,
        long newestCompletedFrame,
        float time,
        float dt,
        float beat,
        DebugStepCut? cut = null)
    {
        _runner?.RunFrame(cmd, target, frameIndex, newestCompletedFrame, time, dt, beat, cut);
    }

    public void Dispose()
    {
        _runner?.Dispose();
        _runner = null;
    }
}
