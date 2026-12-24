using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// The game's clock (Docs/xslang/frame-lists.md §7.1): a program with a <c>FixedStep</c> is given <c>singleton GameClock</c>, by name and
/// with no <c>use</c>. The back end's <c>_spineStepDue</c> moves it on, a step at a time.
/// </summary>
public static class FrameClock
{
    /// <summary>The clock's own module, one of the program's.</summary>
    internal const string Module = "spine.clock";

    public const string Singleton = "GameClock";

    /// <summary>Steps a second when <c>[Rate(n)]</c> says nothing.</summary>
    private const int DefaultRate = 240;

    private const int MostRate = 1920;

    private const string Source = """
        module spine.clock;
        public singleton GameClock
        {
            float speed = 1.0;
            bool paused;
            float time;
            uint step;
            float blend;
            uint lost;
            uint at;
            uint length;
            uint inFrame;
            bool begun;
        }
        """;

    /// <summary>The files, with the clock's when one of them has a <c>FixedStep</c>.</summary>
    public static IEnumerable<(string Label, string Text)> With(IReadOnlyList<(string Label, string Text)> files) =>
        files.Any(f => f.Text.Contains("void FixedStep(", StringComparison.Ordinal)) ? [.. files, (Module, Source)] : files;

    /// <summary>The steps a second of a <c>FixedStep</c>: its <c>[Rate(n)]</c>.</summary>
    internal static int Rate(FrameProgram program, FrameFunction step)
    {
        if (step.Setting("Rate") is not { } rate)
            return DefaultRate;
        if (int.TryParse(rate.Value?.Trim().TrimEnd('u'), NumberStyles.None, CultureInfo.InvariantCulture, out int each) && each is >= 1 and <= MostRate)
            return each;
        program.Problem(step.Module, step.Item.Line, $"[Rate(n)] is how many steps a second, a whole number from 1 to {MostRate}");
        return DefaultRate;
    }

    /// <summary>The test every step's calls are under: whether the game's time has come to the next step, and the step begun when it has.</summary>
    internal static FlatTest Due(FrameFunction step) =>
        new($"{step.Name}/due", new Condition("_spineStepDue()", [], step.Item.Line), false, null, new Dictionary<string, uint>(), null, step.Item.Line, step);
}
