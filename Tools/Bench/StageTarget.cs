using MoonWorks.Graphics;
using Xanadu.Host;
using Xanadu.Slang.Spine;

namespace Xanadu.Bench;

/// <summary>A whole world on the stage the game runs one on: its songs, sounds and clock are the game's.</summary>
internal sealed class StageTarget(SpineStage stage, SpinePlan plan) : IBenchTarget, IDisposable
{
    private readonly SpineTarget _world = new(stage.World!, plan);

    public string Stack => _world.Stack;

    public bool TryLaps(out ReadOnlySpan<byte> laps, out long frame) => _world.TryLaps(out laps, out frame);

    public void Set(string name, Vector4 value) => _world.Set(name, value);

    /// <summary>The clock and the player's input for the frame about to run.</summary>
    public void Play(MoonWorks.Input.Inputs inputs, float time)
    {
        if (stage.Fault is { } fault)
            throw new InvalidOperationException($"the world stopped: {fault}");
        stage.UpdateHost();
        stage.UseClock(time);
        stage.Play(inputs, new Vector2(inputs.Mouse.X, inputs.Mouse.Y), keys: true, buttons: true);
    }

    public void Run(CommandBuffer commands) => stage.Run(commands, stage.LiveFrame());

    public void Dispose() => stage.Dispose();
}
