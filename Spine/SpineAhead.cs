using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// The programs the driver has still to build, as many at once as the device layer has workers: each as the compiler
/// finishes it (<see cref="SpineBackend.Ahead"/>), and what else a plan runs (<see cref="Ask"/>), so its pipelines are on
/// disk (<see cref="SpinePipelineCache"/>) about when the plan is whole. What was asked for <see cref="First"/> goes
/// first, then the largest; one a frame wants before its turn is built by that frame.
/// </summary>
public static class SpineAhead
{
    private sealed class Build(Action run)
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _taken;
        private long _takenAt = long.MaxValue;

        public Task Done => _done.Task;

        /// <summary>The driver has been at it longer than anything takes: whoever asks next has it built afresh.</summary>
        public bool Stuck => !_done.Task.IsCompleted && Environment.TickCount64 - Volatile.Read(ref _takenAt) > CompileLimits.StuckAfter.TotalMilliseconds;

        /// <summary>Builds it, unless another thread has begun to.</summary>
        public void Run()
        {
            if (Interlocked.Exchange(ref _taken, 1) != 0)
                return;
            Volatile.Write(ref _takenAt, Environment.TickCount64);
            try
            {
                run();
                _done.SetResult();
            }
            catch (Exception exception)
            {
                _done.SetException(exception);
            }
        }
    }

    /// <summary>
    /// SPIR-V of so many bytes takes the driver a third of a second or more, on one core: it goes with the first, whoever
    /// asked, or what it is part of ends up waiting for it alone.
    /// </summary>
    private const int Long = 150_000;

    private static readonly PriorityQueue<Build, (int Turn, int Size)> Waiting = new();
    private static readonly ConcurrentDictionary<string, Build> Builds = new();
    private static readonly AsyncLocal<bool> Hurried = new();
    private static GraphicsDevice? _device;
    private static int _builders;

    /// <summary>Starts building what has been compiled, and from now on what is.</summary>
    public static void Use(GraphicsDevice device)
    {
        lock (Waiting)
            _device = device;
        Hire();
    }

    /// <summary>
    /// Listens to the compiler: the driver's workers start as it does, and what it finishes before there is a device waits
    /// for <see cref="Use"/>.
    /// </summary>
    public static void Listen()
    {
        SpineBackend.Compiling = DeviceLayer.StartFarm;
        SpineBackend.Ahead = (entry, shader) => Ask(entry, shader, SpineBackdropCodegen.Images(entry));
    }

    /// <summary>What this thread, and the tasks it starts, compiles and asks for from here on goes before the rest.</summary>
    public static void First() => Hurried.Value = true;

    /// <summary>Has a compute program, which writes <paramref name="images"/> storage textures, built in its turn; done when it is on disk, or at once when it won't be.</summary>
    internal static Task Ask(string name, CompiledShader shader, int images)
    {
        if (SpinePipelineCache.File(SpinePipelineCache.ComputeState, shader.Spirv) is not { } file || SpinePipelineCache.Has(file))
            return Task.CompletedTask;
        Build Made() => new(() =>
        {
            SpinePipelineCache.Build(_device!, shader, images, file, name);
            Builds.TryRemove(file, out Build? _);
        });
        Build build = Builds.AddOrUpdate(file, _ => Made(), (_, waiting) => waiting.Stuck ? Made() : waiting);
        lock (Waiting)
            Waiting.Enqueue(build, (Hurried.Value || shader.Spirv.Length >= Long ? 0 : 1, -shader.Spirv.Length)); // Again when it waits already: this may be sooner.
        Hire();
        return build.Done;
    }

    /// <summary>
    /// Runs <paramref name="build"/>, which has the driver build something no frame waits for yet, after all that was asked
    /// for: on another thread, unless its caller did it by then.
    /// </summary>
    public static void Later(Action build)
    {
        lock (Waiting)
            Waiting.Enqueue(new Build(build), (2, 0));
        Hire();
    }

    /// <summary>Builds <paramref name="file"/>'s program if it waits here, or waits for it if it is being built.</summary>
    internal static void Finish(string file)
    {
        if (!Builds.TryGetValue(file, out Build? build))
            return;
        build.Run();
        build.Done.GetAwaiter().GetResult();
    }

    /// <summary>True once there is a device to build with.</summary>
    internal static bool Working => Volatile.Read(ref _device) is not null;

    private static void Hire()
    {
        lock (Waiting)
            for (; _device is not null && _builders < Math.Min(Waiting.Count, Math.Max(2, DeviceLayer.FarmWorkers)); _builders++)
                Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static void Work()
    {
        for (;;)
        {
            Build? next;
            lock (Waiting)
                if (!Waiting.TryDequeue(out next, out _))
                {
                    _builders--;
                    return;
                }
            next.Run();
        }
    }
}
