using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Entries that are the same code under different names: a system a frame list calls many times is a step each time, and
/// the passed numbers come from the step (<see cref="Doll1Step.FirstRound"/>), so one shader serves them all.
/// </summary>
internal static class SpineSameCode
{
    /// <summary>
    /// For each entry, the place in <paramref name="own"/> (filled with entries' places) of the first one with the same code
    /// but for its system's name. What names a number of its step's (its row of the dispatch sizes, a frame's word) is its step's alone.
    /// </summary>
    public static int[] FirstLike(IReadOnlyList<SpineSlangCodegen.EmittedEntry> entries, List<int> own)
    {
        var seen = new Dictionary<(string, int, string?), int>();
        var first = new int[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            SpineSlangCodegen.EmittedEntry e = entries[i];
            (string, int, string?) code = (e.Suffix.Replace(e.Name, "@", StringComparison.Ordinal), e.Unit,
                FrameWords.NumbersOf(e.Name).Append(SpineLink.Args(e.Name)).Any(n => e.Suffix.Contains(n, StringComparison.Ordinal)) ? e.Name : null);
            if (seen.TryGetValue(code, out first[i]))
                continue;
            seen[code] = first[i] = own.Count;
            own.Add(i);
        }
        return first;
    }

    /// <summary>The steps of a plan read from disk, where each has its own copy of its shader: equal ones share one again.</summary>
    public static Doll1Step[] Shared(Doll1Step[] steps)
    {
        var seen = new Dictionary<string, CompiledShader>(StringComparer.Ordinal);
        return [.. steps.Select(step =>
        {
            string code = Convert.ToHexString(SHA256.HashData(step.Shader.Spirv));
            return step with { Shader = seen.TryGetValue(code, out CompiledShader? first) ? first : seen[code] = step.Shader };
        })];
    }
}
