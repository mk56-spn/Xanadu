using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using MoonWorks.Graphics;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;

namespace Xanadu.Spine;

/// <summary>
/// Has the driver build programs as the compiler finishes each (<see cref="SpineBackend.Ahead"/>), so a plan's pipelines
/// are on disk (<see cref="SpinePipelineCache"/>) about when the plan is whole. The largest go first, as many at once as
/// the device layer has workers; one wanted before its turn is built by whoever wants it, and one being built is waited for.
/// </summary>
public static class SpineAhead
{
    private static readonly PriorityQueue<Lazy<bool>, int> Waiting = new();
    private static readonly ConcurrentDictionary<string, Lazy<bool>> Builds = new();
    private static GraphicsDevice? _device;
    private static int _builders;

    /// <summary>Starts building what has been compiled, and from now on what is.</summary>
    public static void Use(GraphicsDevice device)
    {
        lock (Waiting)
            _device = device;
        Hire();
    }

    /// <summary>Listens to the compiler; what it finishes before there is a device waits for <see cref="Use"/>.</summary>
    public static void Listen() => SpineBackend.Ahead = Add;

    /// <summary>Builds <paramref name="file"/>'s program if it waits here, or waits for it if it is being built.</summary>
    internal static void Finish(string file)
    {
        if (Builds.TryGetValue(file, out Lazy<bool>? build))
            _ = build.Value;
    }

    private static void Add(string name, CompiledShader shader)
    {
        if (SpinePipelineCache.File(SpinePipelineCache.ComputeState, shader.Spirv) is not { } file || System.IO.File.Exists(file))
            return;
        var build = new Lazy<bool>(() =>
        {
            GraphicsDevice device;
            lock (Waiting)
                device = _device!;
            SpinePipelineCache.Build(device, shader, file, name);
            Builds.TryRemove(file, out _);
            return true;
        });
        if (!Builds.TryAdd(file, build))
            return;
        lock (Waiting)
            Waiting.Enqueue(build, -shader.Spirv.Length);
        Hire();
    }

    private static void Hire()
    {
        lock (Waiting)
            for (; _device is not null && _builders < Math.Min(Waiting.Count, Math.Max(2, DeviceLayer.FarmWorkers)); _builders++)
                Task.Run(Work);
    }

    private static void Work()
    {
        for (;;)
        {
            Lazy<bool>? next;
            lock (Waiting)
                if (!Waiting.TryDequeue(out next, out _))
                {
                    _builders--;
                    return;
                }
            _ = next.Value;
        }
    }
}
