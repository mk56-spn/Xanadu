using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;
using XSlang.Frames;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A <c>FixedStep</c> on the GPU (Docs/xslang/frame-lists.md §7.1). The CPU records its calls once for each step it reckons is
/// due; the GPU owns the clock and says, a round at a time, whether one is (<c>_spineStepDue</c>). Time is counted in ticks,
/// <see cref="Ticks"/> a step, so which moment a step stands for never depends on how the frames fell.
/// </summary>
public static class SpineStepCode
{
    /// <summary>Ticks of the clock a step at speed 1.</summary>
    public const int Ticks = FrameClock.Ticks;

    /// <summary>The most steps a frame takes; what is still owed waits for the next.</summary>
    public const int MostRounds = 16;

    /// <summary><c>_spineFrame.phase</c> once a frame's steps are over; 0 is before them, and each round of steps one more.</summary>
    public const uint AfterSteps = 0xFFFFu;

    /// <summary>
    /// The clock moved on, and each event's stream marked: in a step it is read from where the step's own rows begin
    /// (<see cref="SpineEvents"/>), the first step of a frame reading what was sent before it too. When the steps are over the frame reads
    /// everything, but of an <c>[EachClock]</c> event only what is sent from then on.
    /// </summary>
    internal static string Source(SpineIr ir, SpineSlots slots) => ir.StepRate == 0 ? "" : $$"""
        void _spineStepMark(bool from, bool over)
        {
        {{string.Concat(slots.Events.Select(e => $"    {{ uint* c = {SpineEvents.CountPtrFn(e.Identifier)}(); c[2] = from{(ir.Events.Any(v => v.EachClock && v.Name == e.Identifier) ? " || over" : "")} ? min(c[0], c[1]) : 0u; }}\n"))}}
        }
        bool _spineStepDue()
        {
            {{FrameClock.Singleton}}* c = {{FrameCompiler.SingletonBuffer(FrameClock.Singleton)}};
            uint now = _spineFrame.ticks;
            if (!c->begun) { c->begun = true; c->at = now - _spineFrame.frameTicks - {{Ticks}}u; }
            if (_spineFrame.phase == 1u) _spineWorld()->stepsInFrame = 0u;
            int late = int(now - c->at);
            if (c->paused || !(c->speed > 0.0) || late < -{{Second(ir)}}) { c->at = now; return false; }
            c->second = {{Second(ir)}}u;
            c->length = clamp(uint({{Ticks}}.0 / c->speed + 0.5), 1u, {{Second(ir)}}u);
            if (_spineFrame.phase == 1u && late > {{Second(ir)}})
            {
                uint drop = (uint(late) - {{Second(ir)}}u) / c->length;
                c->lost += drop;
                c->at += drop * c->length;
            }
            // A state changes at the top of the next Frame (FrameStates): the steps owed come after it, in later frames.
            if (c->wait || int(now - c->at) < int(c->length)) return false;
            _spineStepMark(_spineWorld()->stepsInFrame > 0u, false);
            c->at += c->length;
            c->step++;
            _spineWorld()->stepsInFrame++;
            c->time = float(c->step) * _spineFrame.stepLength;
            _spineWorld()->stepTime = c->time;
            return true;
        }
        void _spineStepsEnd()
        {
            {{FrameClock.Singleton}}* c = {{FrameCompiler.SingletonBuffer(FrameClock.Singleton)}};
            _spineStepMark(false, true);
        {{string.Concat(slots.Events.Where(e => e.Capacity < SpineEvents.MaxCapacity).Select(e => $"    {SpineEvents.AheadFn(e.Identifier)}();\n"))}}            bool stands = c->paused || !(c->speed > 0.0) || !c->begun;
            uint late = stands ? 0u : uint(max(int(_spineFrame.ticks - c->at), 0));
            if (!stands) c->blend = min(float(late) / float(c->length), 1.0);
            _spineWorld()->shownTime = max(c->time - (1.0 - c->blend) * _spineFrame.stepLength, 0.0);
            _spineWorld()->stepAt = stands ? _spineFrame.ticks : c->at;
            _spineWorld()->stepSpeed = c->paused ? 0.0 : c->speed;
        }

        """;

    /// <summary>The ticks in a second: the most a world runs behind before it lets steps go.</summary>
    private static int Second(SpineIr ir) => ir.StepRate * Ticks;

    /// <summary>
    /// What else each system runs after, so that a <c>FixedStep</c>'s stand together: the row's own order is a chain already, the
    /// CPU's rows and the IDE's edits come before the steps, and what is generated for a frame after them.
    /// </summary>
    internal static string[][] Around(SpineIr ir)
    {
        string[] inside = [.. ir.Doll1Systems.Where(s => s.InStep).Select(s => s.Name)];
        if (inside.Length == 0)
            return [.. ir.Doll1Systems.Select(_ => (string[])[])];
        HashSet<string> row = [.. ir.Row!];
        string head = ir.Row!.First(inside.Contains);
        return [.. ir.Doll1Systems.Select(s => s.Name == head ? [SpineCpuComponents.Step, SpineEdits.Step]
            : s.InStep ? [head]
            : row.Contains(s.Name) || s.Start is not null || s.Name is SpineCpuComponents.Step or SpineEdits.Step || s.Name.StartsWith(SpineIndex.BuildPrefix, System.StringComparison.Ordinal) ? (string[])[]
            : inside)];
    }
}
