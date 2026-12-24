using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Core.Diagnostics;
using Xanadu.Core.Storage;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// What the IDE's launch waits longest for, started as the process starts: its own world and the game it opens with, each
/// compiled beside the window, the fonts and the canvas, then built by the driver once there is a device. What asks for
/// them later finds them made, or on their way (<see cref="SpineBackend.CompileFrames"/> and <see cref="SpinePipelineCache.Warm"/>
/// make a plan once however many ask). The driver builds the world's programs before the game's: the game is shown in it.
/// </summary>
public static class IdeAhead
{
    private static Task<SpinePlan>? _world;
    private static Task _game = Task.CompletedTask;

    /// <summary>The IDE's own world, ready to run.</summary>
    internal static Task<SpinePlan> World => _world ??= Task.Run(() =>
    {
        SpineAhead.First();
        return Made("the IDE's own world", Compile);
    });

    /// <summary>The IDE's own world as a plan.</summary>
    internal static SpinePlan Compile() => SpineModules.CompileFrames("ide.frame", GamePaths.Full("Assets/Shaders/Spine"));

    /// <summary>Starts both. <paramref name="open"/> is the stack asked for on the command line, whole or its last parts; null starts the world alone.</summary>
    public static void Begin(string? open)
    {
        HostRoots.BeginStartup();
        _ = World;
        if (open is not null)
            _game = Task.Run(() => Game(open));
    }

    /// <summary>Whether the game opened with is still being compiled or built by the driver, on other threads that use the graphics device.</summary>
    public static bool GameCompiling => !_game.IsCompleted;

    /// <summary>A mistake in the game is said where the game is asked for, not here.</summary>
    private static async Task Game(string open)
    {
        IShaderStackStore store = ShaderStacks.Store;
        string[] named = [.. store.Places().Where(place => place.Stack && (place.Path == open || place.Path.EndsWith("/" + open, StringComparison.OrdinalIgnoreCase))).Select(place => place.Path)];
        if (named is not [var stack])
            return;
        string joined = ShaderStack.Join(stack, store.Read(stack));
        if (SpineBuild.IsSpine(stack, joined))
            await Made("the game opened with", () => SpineBuild.Plan(stack, joined));
    }

    private static async Task<SpinePlan> Made(string what, Func<SpinePlan> compile)
    {
        using var _ = LaunchTrace.Span(what);
        SpinePlan plan = await Task.Run(compile);
        SpinePipelineCache.Expect(plan);
        SpinePipelineCache.Warm(await HostRoots.Device, plan);
        return plan;
    }
}
