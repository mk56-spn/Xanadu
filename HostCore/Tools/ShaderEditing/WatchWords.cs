using System;
using System.Globalization;
using System.Linq;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What a watch saw (<see cref="SpineWatchRow"/>), in words: the values, the system that wrote and the event it was handling.</summary>
internal static class WatchWords
{
    /// <summary>The words of a value: its numbers, or what the entity lacked.</summary>
    public static string Value(SpineWatchTarget target, SpineWatchState state, uint[] words) => state switch
    {
        SpineWatchState.NoEntity => "no entity",
        SpineWatchState.NoComponent => "no such component",
        _ => Numbers(target.Field, words),
    };

    /// <summary>A change: what the value was and became, or what happened to its entity.</summary>
    public static string Change(SpineWatchTarget target, SpineWatchRow row)
    {
        string old = Value(target, row.OldState, row.Old), now = Value(target, row.NewState, row.New);
        return (row.OldState, row.NewState) switch
        {
            (SpineWatchState.Present, SpineWatchState.NoEntity) => $"{old} -> entity deleted",
            (SpineWatchState.Present, SpineWatchState.NoComponent) => $"{old} -> component removed",
            (SpineWatchState.NoEntity, SpineWatchState.Present) => $"entity made with {now}",
            (SpineWatchState.NoComponent, SpineWatchState.Present) => $"component added with {now}",
            (SpineWatchState.NoEntity, SpineWatchState.NoComponent) => "entity made without the component",
            (SpineWatchState.NoComponent, SpineWatchState.NoEntity) => "entity deleted, without the component",
            _ => $"{old} -> {now}",
        };
    }

    /// <summary>The system after which the value was seen changed, by its call path.</summary>
    public static string Writer(SpinePlan plan, SpineMoment at) => at.Steps == 0 || at.Steps > plan.Doll1Steps.Count ? "nothing: it changed between frames"
        : plan.Doll1Steps[at.Steps - 1] switch
        {
            { Name: SpineEdits.Step } => "an edit made in the IDE",
            { Name: SpineCpuComponents.Step } => "a value the host sent",
            var step => step.Label,
        };

    /// <summary>The event the system was handling, as far as it can be known: it can when the system ran over exactly one.</summary>
    public static string Event(SpinePlan plan, SpineWatchRow row)
    {
        if (row.At.Steps == 0 || row.At.Steps > plan.Doll1Steps.Count)
            return "no event";
        int[] handled = SpineWatch.Handled(plan, plan.Doll1Steps[row.At.Steps - 1].Name);
        if (handled.Length == 0)
            return "handles no event";
        if (handled.Length > 1 || row.Events is null)
            return $"event not known: it reads {string.Join(", ", handled.Select(e => plan.Events[e].Name))}";
        SpineEventSlot stream = plan.Events[handled[0]];
        return row.Events switch
        {
            0 => $"no {stream.Name} that frame",
            1 => $"handling {stream.Name}{Fields(stream, row.Event ?? [])}",
            var count => $"event not known: one of {count} {stream.Name}",
        };
    }

    /// <summary>What to say with the world put at <paramref name="goal"/>: what happened there, or that the rerun (<paramref name="report"/>) didn't do it again.</summary>
    public static (string Text, bool Good) Arrival(SpinePlan plan, string name, SpineWatchTarget target, SpineWatchRow goal, SpineWatchReport report, long frame)
    {
        bool same = report.Rows.Any(r => r.At == goal.At && r.OldState == goal.OldState && r.NewState == goal.NewState && r.Old.SequenceEqual(goal.Old) && r.New.SequenceEqual(goal.New));
        string what = $"{name}: {Change(target, goal)}", where = $"frame {frame}, after {Writer(plan, goal.At)}";
        return !same ? ($"{what} was seen in {where}, but this rerun didn't repeat it: it has {Value(target, report.State, report.Value)} here", false)
            : ($"{what} in {where}, {Event(plan, goal)}{(goal.At.Frame == 0 ? ". The run's first frame can't be held: this is the next" : "")}", true);
    }

    /// <summary>A field's numbers, from its row's first word on.</summary>
    public static string Of(SpineFieldSlot field, ReadOnlySpan<uint> row) => Numbers(field, row[(field.Offset / 4)..]);

    private static string Fields(SpineEventSlot stream, uint[] words)
    {
        string[] fields = [.. stream.Fields.OrderBy(f => f.Value.Offset)
            .Where(f => f.Value.Offset % 4 == 0 && f.Value.Size % 4 == 0 && f.Value.Size <= 16 && f.Value.Offset + f.Value.Size <= words.Length * 4 && !f.Key.EndsWith(".gen", StringComparison.Ordinal))
            .Select(f => $"{f.Key} {Numbers(f.Value, words.AsSpan(f.Value.Offset / 4))}")];
        return fields.Length == 0 ? "" : $" ({string.Join(", ", fields)})";
    }

    private static string Numbers(SpineFieldSlot field, ReadOnlySpan<uint> words)
    {
        string[] numbers = new string[Math.Min(field.Size / 4, words.Length)];
        for (int i = 0; i < numbers.Length; i++)
            numbers[i] = !field.Whole ? BitConverter.UInt32BitsToSingle(words[i]).ToString("0.####", CultureInfo.InvariantCulture)
                : field.Signed ? ((int)words[i]).ToString(CultureInfo.InvariantCulture) : words[i].ToString(CultureInfo.InvariantCulture);
        return numbers.Length == 1 ? numbers[0] : $"({string.Join(", ", numbers)})";
    }
}
