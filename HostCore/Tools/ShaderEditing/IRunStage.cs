using System.Collections.Generic;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What a <see cref="WorldRun"/> needs of the stage its world runs on (<see cref="SpineStage"/>).</summary>
internal interface IRunStage
{
    bool Active { get; }
    string? Fault { get; }
    ISpineWorld? World { get; }
    uint Frame { get; set; }
    SpineSounds Sounds { get; }
    SpineFrame LiveFrame(float time, float dt);
    void Tune(IEnumerable<SpineTune> tunes);
    void Restart();
    void PutMusic(SpineMusicRow music);
    void Run(CommandBuffer commands, SpineFrame given, DebugStepCut? cut = null);
    string? Show(SpinePlan plan, bool keep = true);

    /// <summary>Whether a scene load or instance is applying entities into the world: held frames are committed, not re-run.</summary>
    bool SceneApplying => false;

    /// <summary>The world was put back from a snapshot: a scene operation in flight is cancelled.</summary>
    void SceneRestored() { }
}
