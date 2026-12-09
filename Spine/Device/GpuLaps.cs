using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Xanadu.Spine.Device;

/// <summary>
/// The cycles a stack times inside its own shaders (xanadu.cycles): any <c>[Reported] List&lt;uint&gt; laps</c> it
/// declares. Its slots only grow, so what each gained between two read backs, over the frames between, is its cost a
/// frame; <see cref="GpuTimes"/> prints that with the groups' times.
/// </summary>
public static class GpuLaps
{
    /// <summary>The list's name in a stack.</summary>
    public const string List = "laps";

    private sealed class Stack
    {
        public uint[] Last = [];
        public long Frame;
        public double[] Gained = [];
        public double[] Rate = [];
        public long Frames;
    }

    private static readonly Dictionary<string, Stack> Stacks = [];

    /// <summary>A stack's laps as read back from <paramref name="frame"/>.</summary>
    public static void Read(string stack, ReadOnlySpan<byte> bytes, long frame)
    {
        ReadOnlySpan<uint> now = MemoryMarshal.Cast<byte, uint>(bytes);
        if (!Stacks.TryGetValue(stack, out Stack? held) || held.Last.Length != now.Length)
        {
            Stacks[stack] = new Stack { Last = now.ToArray(), Frame = frame, Gained = new double[now.Length], Rate = new double[now.Length] };
            return;
        }

        long deltaFrames = Math.Max(1, frame - held.Frame);
        for (int k = 0; k < now.Length; k++)
        {
            double diff = unchecked(now[k] - held.Last[k]);
            held.Gained[k] += diff;
            held.Rate[k] = held.Rate[k] == 0 ? diff / deltaFrames : held.Rate[k] * 0.8 + (diff / deltaFrames) * 0.2;
            held.Last[k] = now[k];
        }

        held.Frames += frame - held.Frame;
        held.Frame = frame;
    }

    /// <summary>Smoothed cycles per frame for each <c>laps</c> slot of <paramref name="stack"/>, or empty if none.</summary>
    public static ReadOnlySpan<double> Rates(string stack) =>
        Stacks.TryGetValue(stack, out Stack? held) ? held.Rate : [];

    /// <summary>A line per stack with laps: each slot that moved, in thousands a frame since the last call.</summary>
    public static void Print(StringBuilder text)
    {
        foreach ((string name, Stack stack) in Stacks)
        {
            if (stack.Frames == 0)
                continue;
            text.Append($"  laps {name}, thousands a frame:");
            for (int k = 0; k < stack.Gained.Length; k++)
                if (stack.Gained[k] > 0)
                    text.Append($"  [{k}] {stack.Gained[k] / stack.Frames / 1000:0.000}");
            text.AppendLine();
            Array.Clear(stack.Gained);
            stack.Frames = 0;
        }
    }
}
