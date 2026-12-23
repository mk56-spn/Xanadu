using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The changes of a value, for INSPECT's HISTORY (<see cref="WatchSearch"/>): newest first, as far back as the frames run
/// again so far reach.
/// </summary>
internal sealed class WatchHistory(WatchedValue value)
{
    /// <summary>The most changes one list holds; OLDER lists those before it.</summary>
    public const int Most = 150;

    public WatchedValue Value { get; } = value;

    /// <summary>The moment the list ends before; null for the one the run was at when it was asked for.</summary>
    public SpineMoment? Until { get; init; }

    /// <summary>The changes, newest first.</summary>
    public List<SpineWatchRow> Rows { get; } = [];

    /// <summary>The tape frame the list reaches back to; null before any was run again.</summary>
    public int? Reach { get; set; }

    /// <summary>Whether what is kept of the run goes further back than the list.</summary>
    public bool More { get; set; }

    /// <summary>The first difference seen between the run and the rerun the list was made from; null while they agree.</summary>
    public string? Differs { get; set; }

    /// <summary>What the value was where the next stretch added ends, as the run had it; null when that isn't known.</summary>
    public (SpineWatchState State, uint[] Value)? Follows { get; set; }

    /// <summary>
    /// Adds the changes of the stretch before those listed; whether some of it had to be left out. A stretch that ends at
    /// frame <paramref name="joins"/> right before the last one must end on the value the run had there.
    /// </summary>
    public bool Add(SpineWatchReport stretch, long? joins)
    {
        if (joins is { } frame && Follows is var (state, was) && (state != stretch.State || !was.SequenceEqual(stretch.Value)))
            Differs ??= $"the rerun came to {WatchWords.Value(Value.Target, stretch.State, stretch.Value)} at frame {frame}, where the run had {WatchWords.Value(Value.Target, state, was)}";
        // What the stretch's snapshot held: the value before its first change.
        Follows = stretch.Total == 0 ? (stretch.State, stretch.Value) : stretch.Total > stretch.Rows.Count ? null : (stretch.Rows[0].OldState, stretch.Rows[0].Old);
        Rows.AddRange(stretch.Rows.Reverse().Take(Most - Rows.Count));
        return Rows.Count == Most || stretch.Total > stretch.Rows.Count;
    }
}
