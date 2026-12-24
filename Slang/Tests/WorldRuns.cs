using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using MoonWorks.Graphics;
using MoonWorks.Input;
using NUnit.Framework;
using Xanadu.Core.Storage;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Runs a world over frames of given lengths, with the same input at the same moments, and says what it holds at given moments
/// (<see cref="SpineWorldHash"/>): two runs that differ only in their frames are compared by it.
/// </summary>
internal static class WorldRuns
{
    /// <summary>Hashes of the world at each moment asked for, by part.</summary>
    public sealed record Seen(IReadOnlyList<IReadOnlyDictionary<string, ulong>> At, SpineBackup? Last)
    {
        /// <summary>The first moment and parts that differ from <paramref name="other"/>'s; null when none do.</summary>
        public string? Differs(Seen other, Func<string, bool>? counts = null)
        {
            for (int i = 0; i < At.Count; i++)
                if (SpineWorldHash.Differ(At[i], other.At[i]).Where(p => counts?.Invoke(p) ?? true).ToArray() is { Length: > 0 } parts)
                    return $"sample {i}: {string.Join(", ", parts.Take(12))}{(parts.Length > 12 ? $" and {parts.Length - 12} more" : "")}";
            return null;
        }
    }

    public static double[] Even(double fps, double seconds) => [.. Enumerable.Range(1, (int)Math.Round(fps * seconds)).Select(f => f / fps)];

    /// <summary>Frames of any length from 1 to 30 ms, and a stall of <paramref name="stall"/> seconds each second, that end at each whole quarter of a second.</summary>
    public static double[] Uneven(int seed, double seconds, double stall = 0)
    {
        var random = new Random(seed);
        var ends = new List<double>();
        double at = 0;
        while (at < seconds - 1e-9)
        {
            double whole = Math.Floor(at * 4 + 1e-6) / 4 + 0.25;
            bool stalls = stall > 0 && ends.Count > 0 && Math.Floor(at) != Math.Floor(ends.Count > 1 ? ends[^2] : 0);
            double next = at + (stalls ? stall : 0.001 + random.NextDouble() * 0.029);
            // A stall runs past the quarters on its way: only the end has to be met.
            at = stalls ? Math.Min(next, seconds) : next > whole - 0.0005 ? whole : next;
            ends.Add(at);
        }
        return [.. ends];
    }

    /// <summary>
    /// The world after each of <paramref name="ends"/> (seconds) that is one of <paramref name="samples"/>. The host hears of a frame
    /// <paramref name="late"/> frames after it, as with frames in flight.
    /// </summary>
    public static Seen Run(SpinePlan plan, double[] ends, double[] samples, IReadOnlyList<TimedInput>? input = null, int late = 2) =>
        GpuSpine.Require().Run(plan, device => Run(device, [plan], ends, samples, input, late)[0]);

    /// <summary>The same for <paramref name="copies"/> worlds at once, a frame of each in turn.</summary>
    public static Seen[] Together(SpinePlan plan, int copies, double[] ends, double[] samples, IReadOnlyList<TimedInput>? input = null, int late = 2) =>
        GpuSpine.Require().Run(plan, device => Run(device, [.. Enumerable.Repeat(plan, copies)], ends, samples, input, late));

    private static Seen[] Run(GraphicsDevice device, SpinePlan[] plans, double[] ends, double[] samples, IReadOnlyList<TimedInput>? input, int late)
    {
        Texture target = Texture.Create2D(device, "spine:runs-target", 64, 64, TextureFormat.R8G8B8A8Unorm, TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
        ISpineWorld[] worlds = [.. plans.Select(_ => SpineWorlds.Create(device))];
        var seen = worlds.Select(_ => new List<IReadOnlyDictionary<string, ulong>>()).ToArray();
        SpineBackup?[] last = new SpineBackup?[worlds.Length];
        var log = new SpineInputLog();
        var flying = new Queue<Fence>();
        try
        {
            for (int w = 0; w < worlds.Length; w++)
                worlds[w].Load(plans[w]);
            int given = 0;
            uint buttons = 0;
            uint[] keys = new uint[8];
            Vector2 pointer = default;
            double before = 0;
            long run = 0;
            // One frame more than asked, for a snapshot is taken as the frame after it starts.
            for (int f = 0; f <= ends.Length; f++)
            {
                double end = f < ends.Length ? ends[f] : ends[^1] + 1 / 240.0;
                long at = Ticks(end);
                var now = new List<TimedInput>();
                for (; input is not null && given < input.Count && input[given].At <= at; given++)
                {
                    TimedInput i = input[given];
                    now.Add(i);
                    pointer = i.Pointer;
                    if (i.Change == InputChange.Move) continue;
                    bool down = i.Change == InputChange.Down;
                    if (i.Device == InputDevice.Mouse) buttons = down ? buttons | 1u << i.Index : buttons & ~(1u << i.Index);
                    else keys[i.Index >> 5] = down ? keys[i.Index >> 5] | 1u << (i.Index & 31) : keys[i.Index >> 5] & ~(1u << (i.Index & 31));
                }
                log.Take(now, at, place => place, true, true);
                (SpineButtonRow[] changes, SpineMoveRow[] moves) = log.Give(at, then => ((float)(then / (double)Stopwatch.Frequency), 0));
                bool sample = f > 0 && samples.Any(s => Math.Abs(s - ends[f - 1]) < 1e-6);
                if (sample) Settle((float)ends[f - 1], (uint)f);
                // Each world's frame is sent before the next is recorded, as the hosts do (SentAtOnce): a snapshot submits, and
                // SDL may then move buffers another world's recorded frame has the addresses of.
                foreach (ISpineWorld world in worlds)
                {
                    CommandBuffer commands = device.AcquireCommandBuffer();
                    if (sample) world.Snapshot(0, spill: true);
                    SpineInput.Send(world.Bridge, new SpineInputFrame([.. keys], new SpinePointerRow(pointer, buttons, 0), [], changes, moves, default, []));
                    world.RunFrame(commands, target, run, run - late, new SpineClock((uint)f, (float)end, (float)(end - before), 0f));
                    flying.Enqueue(device.SubmitAndAcquireFence(commands));
                }
                run++;
                Land(sample || f == ends.Length ? 1 : (late - 1) * worlds.Length + 1); // What the next frame is told is finished is.
                before = end;
                if (!sample) continue;
                for (int w = 0; w < worlds.Length; w++)
                {
                    for (int tries = 0; worlds[w].SnapshotInfo(0) is not { InRam: true }; tries++)
                    {
                        Assert.That(tries, Is.LessThan(20_000), "the snapshot reached RAM");
                        worlds[w].Listen(run - 1);
                        Thread.Sleep(1);
                    }
                    Assert.That(worlds[w].ExportSnapshot(0, out last[w]), Is.True);
                    seen[w].Add(SpineWorldHash.Of(last[w]!));
                }
            }
            return [.. seen.Zip(last, (s, l) => new Seen(s, l))];

            void Land(int most)
            {
                while (flying.Count >= most)
                {
                    Fence done = flying.Dequeue();
                    device.WaitForFence(done);
                    device.ReleaseFence(done);
                }
            }

            // A world held for room finishes its frames in ones that take no time, so it is seen as it is after them all.
            void Settle(float time, uint frame)
            {
                for (int tries = 0; ; tries++)
                {
                    Land(1);
                    foreach (ISpineWorld world in worlds) world.Listen(run - 1);
                    if (worlds.All(world => world.Settled)) return;
                    Assert.That(tries, Is.LessThan(64), "the world got the room it waited for");
                    foreach (ISpineWorld world in worlds)
                    {
                        CommandBuffer commands = device.AcquireCommandBuffer();
                        world.RunFrame(commands, target, run, run - 1, new SpineClock(frame, time, 0f, 0f));
                        flying.Enqueue(device.SubmitAndAcquireFence(commands));
                    }
                    run++;
                }
            }
        }
        finally
        {
            foreach (ISpineWorld world in worlds) world.Dispose();
            target.Dispose();
        }
    }

    public static long Ticks(double seconds) => (long)Math.Round(seconds * Stopwatch.Frequency);
}
